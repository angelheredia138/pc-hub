# PC Hub — Bobo, phase 2: voice

Read `prompts/13-pc-hub-roadmap.md` first, then "Phase 2 preview" in
`22-bobo-face.md`. Branch `feat/bobo-voice`. **Plan approved 2026-12-10** (answers under
"Decisions" at the end). Start with slice 1, the wake-word spike.

This item spans the PC agent, the Pi backend, the frontend, and one small change in the
developer's **GamingAutomation** repo (`%USERPROFILE%\GamingAutomation`, C# 5, see
`21-clips-on-the-hub.md`).

## What the developer asked for (decided, don't re-litigate)

- Wake word is **"Bobo"** alone (never "Hey Bobo"). A cheap detector listens all the
  time; Whisper then confirms that what was said really contains "Bobo".
- A **listening chime in the headset**, then the reply **on screen** (no spoken reply).
- The command may come **before** the name ("clip that, Bobo"): keep the last ~5 s of mic
  audio. Nice to have; don't bend over backwards for it.
- Commands: pause / play / skip / back; song volume and PC volume; phone battery; texts
  from someone; Discord mute / deafen; clips today; **"Bobo, clip that"** (the only
  command that mutes Discord, through the existing clip-naming flow); **"Bobo, open
  Valorant / open Firefox / go to YouTube"** from a fixed allowlist only. Spoken text is
  never run as a command.
- Bobo gets **`listening`** and **`thinking`** moods.
- The mic is the **PC headset mic** (the same one clip naming uses).
- Declined: timers/alarms, Alexa, phone reminders, "Hey Bobo", muting Discord for
  anything but clipping, animal styles for now, a mouth.

## The shape

```
 headset mic
     │  16 kHz mono, always on, nothing saved
     ▼
 PcHubAgent (PC) ── Voice/ ───────────────────────────────────────────────┐
   ring buffer (5 s) ─▶ wake word "bobo" (ONNX) ─▶ chime ─▶ record to silence
                                                  ─▶ Whisper (base.en, CPU)
                                                  ─▶ contains "bobo"? else drop quietly
     │ voice.state {listening|thinking|idle}, voice.heard {id, text}
     ▼  (existing wss link, same seq rules)
 Pi backend: VoiceIntentParser (pure) ─▶ VoiceCommandRunner
     │  Spotify, phone battery, texts, clips today: answered on the Pi
     │  PC volume, Discord, open app, clip that: agent commands back down the link
     ▼
 Screens: Bobo listening → thinking → reply (bubble or toast), via /api/pc/events
```

**Why the agent and not GamingAutomation:** the agent is .NET 8 with NuGet (ONNX Runtime,
Whisper.net), already captures audio, plays sounds and holds the Pi link.
GamingAutomation is compiled by the .NET Framework csc (C# 5, no NuGet). It only gains a
"save the replay" command.

**Why parse on the Pi:** the Pi already holds Spotify, the phone (battery, texts) and the
clips list, and it already sends the agent commands. One parser, tested in
`dotnet test backend`, and the agent stays a microphone with an ear.

## The PC agent

### Hearing "Bobo"

- **Detector: openWakeWord, run from .NET** with `Microsoft.ML.OnnxRuntime` (CPU). Its
  pipeline is three small ONNX models: `melspectrogram.onnx` (80 ms frames) →
  `embedding_model.onnx` → our `bobo.onnx` (a score 0–1 per frame). No Python at run
  time. Expect well under 1% of one core.
- **There is no ready-made "bobo" model, so we train one.** openWakeWord's training
  script makes thousands of synthetic "bobo"s with Piper TTS and trains against its
  negative set. Run it in the PC's **WSL Ubuntu** on the RTX 4060 (about an hour; Google
  Colab is the fallback). Then add **the developer's own voice**: a CLI
  `PcHubAgent.exe --record-bobo` records ~30 "Bobo"s and a few minutes of normal
  talking for a fine-tune and for picking the threshold.
- "Bobo" is only two syllables, and short words cause more false wakes. That's why
  Whisper double-checks each one: a false wake costs one chime and ~1 s of CPU, and
  nothing happens.
- **The recordings and the trained model stay out of git** (the repo is public, and the
  model is trained on the developer's voice). They live in `%LOCALAPPDATA%\PcHubAgent\voice\`.
  `install-agent.ps1` copies the model in from a path given once.
- **Fallback if training disappoints:** skip the detector. A voice detector cuts each
  phrase, and `tiny.en` Whisper checks every phrase for "bobo". There's no training,
  but it costs more CPU while talking on Discord. Measure it before choosing.

### After the wake word

1. Play the **listening chime** (`SoundService`, new `listen` sound; a short soft one, not
   the text ding). Send `voice.state listening`.
2. Keep recording until ~0.8 s of quiet after speech, up to 6 s (wait up to 4 s if only
   "Bobo" was said).
3. Send `voice.state thinking`. Transcribe **the 5 s before the wake word plus what
   followed** with Whisper `base.en` (measured: 1.2–1.5 s on the i5-13400F, CPU, below
   normal priority, 4 threads). Use **Whisper.net** (NuGet, wraps whisper.cpp), keep the
   model loaded (~200 MB RAM), and reuse `ggml-base.en.bin` from GamingAutomation's
   `tools\whisper\models`. The prompt lists "Bobo", the commands, and the allowlist names.
4. Look for "bobo" (or a near miss like "bo bo", "boba", "bubba"); cut the command out
   around it (before or after). None found: `voice.state idle`, log it, done. Found:
   `voice.heard {id, text}` with the command only.

### Rules

- **Pause while clip naming listens** (the agent already knows from `clips.state`), so a
  clip's name is never read as a command.
- Nothing is written to disk except while `--record-bobo` runs. The log shows scores and
  transcripts at debug only.
- Off switch: hub **Settings › Bobo › Listen for "Bobo"**, sent down as
  `voice.setEnabled`. When it's off, the mic isn't opened at all.
- Settings in the agent's `appsettings.Local.json`, `Voice` section: `Microphone`
  (a name match; empty means the default communications mic), `Threshold`, `ModelPath`,
  `WhisperModel`, `Apps` and `Sites` (below).
- CLI for tuning, like `--hear-levels`: `--hear-bobo` prints live scores, wakes and
  transcripts without the hub.

### New agent commands from the Pi

| Command | Does |
| --- | --- |
| `voice.setEnabled {enabled}` | Opens or closes the mic |
| `apps.open {key}` | Starts an entry from `Voice:Apps` or opens one from `Voice:Sites` in the default browser. An unknown key is refused. The key is the only thing that crosses the link |
| `clips.save` | Sends `clip.save` down the GamingAutomation pipe (below). Error `CLIPS_UNAVAILABLE` when it isn't connected |

The allowlist goes into the agent's hello and snapshot (keys and labels only), so the Pi's
parser knows the names it can match. Examples, set by the developer:
`valorant` → Riot Client with `--launch-product=valorant --launch-patchline=live`;
`firefox` → `firefox.exe`; `youtube` → `https://www.youtube.com`.

### GamingAutomation

One new pipe command, `clip.save`: it asks OBS (its existing `ObsClient`, obs-websocket
`SaveReplayBuffer`) to save the replay. Everything after that is today's flow: the ding,
the Discord mute, "Say a name…", the rename and the hub toast. Compile with csc 5; rebuild
with `build.cmd`.

## The Pi backend

- **Contract:** `voice.state`, `voice.heard` and the three commands, mirrored in
  `PcHub.Infrastructure/Discord/AgentProtocol.cs` (the contract is duplicated on purpose).
- **`VoiceIntentParser`** (pure, table-tested): text in, one intent out. Forgiving
  matching ("skip", "next song", "skip this"; "turn it down"; numbers as words or
  digits; "texts from mom", "did Alex text me"). Unknown → `unknown` with the text.
- **`VoiceCommandRunner`**: runs an intent and pushes a reply.
  - Spotify pause, play, skip, back and song volume: Spotify calls need a token, and
    today only the controllers resolve one (from the cookie). Pull the
    resolve-and-refresh out of `SpotifyControllerBase` into a service that can also use
    the hub's one saved session.
  - Phone battery: the phone hub's last level. "Texts from X": the missed list (last 24 h),
    matched loosely on sender or group. Clips today: from `clips.state` (newest 20 only;
    good enough).
  - PC volume: `audio.setVolume`. Discord mute/deafen: `setSelfMute`/`setSelfDeaf`, the
    same path as the hub's buttons. Open: `apps.open`. Clip that: `clips.save`.
- **Screens:** a `bobo` section on `/api/pc/events`: `{phase: listening|thinking|reply,
  text?, ok?, at}`. A reply clears itself after ~6 s.

## The screen

- Moods `listening` (eyes a little wider and lifted, a slow "breathing" scale) and
  `thinking` (eyes glance up to one side, quick small blinks). They sit just under `alert`
  in `pickMood`'s priority. Same rules as phase 1: clip paths, transforms only, no
  filters, and nothing drawn over the toast stack.
- The reply: "Paused", "Phone battery 62%", "Discord muted", "Opening Valorant", "I didn't
  catch that: '…'". It shows in a speech bubble next to Bobo, or as a toast where he
isn't shown ("Decisions" 1). "Texts from X" shows
  the texts themselves, newest first, up to three. A tap opens the missed list.
- Settings › Bobo: **Listen for "Bobo"** (`boboVoice`, both settings models; an old
  settings file reads as on).

## Spike status (2026-12-10, end of the planning session)

- **WSL is ready:** Ubuntu 24.04, the RTX 4060 shows up in `nvidia-smi` (driver 621.47),
  Python 3.12 with venv, 955 GB free, 16 threads, ~7 GB RAM (WSL default). openWakeWord's
  training stack (piper-phonemize) wants **Python 3.10**: install it with `uv` in a venv
  under `~/bobo-wake/`, not the system Python.
- **Downloads it needs (sizes checked; ask the developer before fetching):**
  - `openwakeword_features_ACAV100M_2000_hrs_16bit.npy`: **17.3 GB**, the negative
    set, from the Hugging Face dataset `davidscripka/openwakeword_features`;
  - `validation_set_features.npy`: 0.18 GB, from the same dataset;
  - the Piper voice `en_US-libritts_r-medium.pt`: 0.2 GB, from the
    `rhasspy/piper-sample-generator` v2.0.0 release, for the synthetic "bobo"s;
  - `davidscripka/MIT_environmental_impulse_responses`: small, for room echo;
  - optional background noise (AudioSet or FMA clips) for robustness: size it first.
    The headset mic is fairly clean, so try without.
- Then follow openWakeWord's `notebooks/automatic_model_training.ipynb` as a script:
  a YAML config with `target_phrase: ["bobo"]`, a few spelled variants
  ("bo bo", "bobo"), and ~20–50k generated clips. Train, export `bobo.onnx`, and copy it
  to `%LOCALAPPDATA%\PcHubAgent\voice\`.
- **Started 2026-12-10 ~17:00 (developer approved the download on C:, inside WSL, as
  long as it's deleted after training):**
  - `~/bobo-wake/download.sh` → `~/bobo-wake/data/` (log `download.log`;
    `download.done` when finished). Ran at ~100 MB/s.
  - `~/bobo-wake/setup.sh` → `setup.log`, `setup.done`. It does:
    - a standalone `uv` in `uvbin/` (WSL has no `python3-venv`, and sudo there needs
      the developer's password);
    - Python 3.10 at `venv/`;
    - clones of `openWakeWord` and `piper-sample-generator` (Piper model copied
      into its `models/`);
    - torch 2.4.1 cu121 plus the notebook's pinned training deps;
    - a CUDA check.
  - If either script failed, read its log, fix it, and re-run it. Both resume
    (`wget -c`, existing clones are skipped).
- **Done:** the downloads (17.3 GB features, validation, Piper model) and the setup
  (`setup.done`; `cuda True NVIDIA GeForce RTX 4060`). Fixes needed along the way:
  - `setuptools<70` (`pronouncing` imports `pkg_resources`);
  - `piper-sample-generator` checked out at tag **v2.0.0** (newer `main` moved
    `generate_samples.py`);
  - the MIT echo set fetched into `data/mit_rirs` (270 wavs; train.py scans it even
    when only generating).
- **Config:** `~/bobo-wake/bobo.yml`. Targets are "bobo" and "bo bo". The negatives
  are near-misses (boba, bubba, hobo, bonobo, go go, yo yo, mojo, bobby, robo…).
  20k train / 2k val clips, dnn 32, 50k steps.
- **Running (started ~17:08):** `~/bobo-wake/generate.sh` → `generate.log`, which ends
  with `GEN-DONE`. It runs `train.py --generate_clips` on the GPU (~5 GB VRAM).
- **Next steps, in order:**
  1. Background noise. `data/background/` is **empty**, and `--augment_clips` mixes
     noise into every clip, so it needs some. Options:
     - a small set: a few hundred AudioSet/FMA clips (size it, ask the developer);
     - or record ~10 min of the developer's own room or game audio with the agent.
     Then run `train.py --training_config bobo.yml --augment_clips`.
     **2026-12-10:** the developer said yes to ~1 h of FMA music (~115 MB).
     `~/bobo-wake/background.sh` is written but was **not run**: Claude Code's auto-mode
     check blocked it, most likely because `load_dataset("rudraml/fma", …,
     trust_remote_code=True)` runs that dataset's loading script from Hugging Face.
     The developer decides:
     - allow it and run it;
     - find a parquet/plain-file music set that needs no remote code;
     - record their own room or game audio;
     - or make a few minutes of synthetic noise locally (pink/brown noise; no
       download; less robust to music, but Whisper double-checks every wake).
     **Picked: synthetic noise.** `~/bobo-wake/make_noise.py` wrote 60 × 30 s wavs
     (56 MB) to `data/background`: white, pink and brown noise, with swells, bursts or
     hum. `background.sh` (FMA) was deleted unrun. If Bobo turns out to be weak over
     music, revisit with real music.
  - Generation finished at 17:15. Augmenting needed openWakeWord's own
    `melspectrogram.onnx` and `embedding_model.onnx` (v0.5.1 release, ~1 MB each), so
    `~/bobo-wake/fetch_models.py` puts them in the package's `resources/models`. The
    agent needs these same two files at run time.
  - At 17:22 `train.log` held an earlier `AUGMENT-DONE` and then a `--train_model`
    failure: `bobo_model/bobo/positive_features_test.npy` was missing. Meanwhile
    `--augment_clips` (pid 435) was still computing features (only
    `positive_features_train.npy` existed). If training fails the same way again,
    re-run `--augment_clips` alone until all four `*_features_*.npy` exist, then
    `--train_model`.
  - **17:38: training was killed by WSL's out-of-memory killer** at step 37,500 of
    50,000 (~115 steps/s, so ~6 min in). The process had ~6 GB resident, and WSL has
    only ~7 GB RAM. Augmenting finished: all four `*_features_*.npy` files exist, so
    only `--train_model` needs re-running. No `bobo.onnx` yet. Fixes, either or both:
    - give WSL more memory: `memory=12GB` in `%USERPROFILE%\.wslconfig`, then
      `wsl --shutdown` (a system setting; **ask the developer first**);
    - make the run lighter in `bobo.yml`: `steps: 30000`, or `"ACAV100M_sample": 512`.
    Re-run with
    `source venv/bin/activate && python openWakeWord/openwakeword/train.py --training_config bobo.yml --train_model`.
  - **17:42: the developer approved 12 GB.** `%USERPROFILE%\.wslconfig` is now
    `[wsl2] memory=12GB` (there was no file before; PC has 16 GB). After
    `wsl --shutdown`, WSL shows 11 GB. `~/bobo-wake/retrain.sh` re-runs only
    `--train_model` → `train.log` (`TRAIN-DONE` at the end), ~95 steps/s, ~9 min.
    Consider dropping `memory=` again after the spike (ask; it only matters while
    WSL runs).
  - **17:56: `bobo_model/bobo.onnx` exists (205 KB).** Training then failed while
    converting to TFLite (`No module named 'onnx_tf'`). That's harmless: we only need
    the ONNX file, and it was saved first. The final scores on the synthetic test set
    were accuracy 0.585, **recall 0.171**, false positives per hour 0.0. So it's very
    strict: it caught only ~17% of the synthetic "bobo"s at its default 0.5
    threshold.
    **Next session, first:**
    1. Try it on the developer's real voice at lower thresholds (0.1–0.3) before
       retraining. Synthetic recall often understates a real voice.
    2. If it's still weak, retrain with `max_negative_weight: 500` (it was 1500),
       and/or more steps, and/or the developer's own recorded "bobo"s.
    3. To stop the TFLite error, comment out the `convert_onnx_to_tflite` call
       (train.py ~line 909), or install `onnx_tf`. It isn't needed either way.
  - **Restarted 17:16:** `~/bobo-wake/train.sh` (log `train.log`). It waits for
    `generate.sh` to finish, then runs `--augment_clips` (`AUGMENT-DONE`), then
    `--train_model`, and ends with `TRAIN-DONE` after listing
    `bobo_model/*.onnx`. The GPU is busy until then. **Next session: read
    `train.log` first.**
  2. `train.py --training_config bobo.yml --train_model` → `bobo_model/bobo.onnx`.
  3. Then the agent CLI `--hear-bobo` and the measurements in "Order of work" 1.
- **Cleanup after training (promised to the developer):**
  - `rm -rf ~/bobo-wake/data` (and the generated clips).
  - WSL's disk (`ext4.vhdx` under `%LOCALAPPDATA%\Packages\CanonicalGroupLimited.Ubuntu_…`)
    does **not** shrink by itself. Give the space back to C:, either with
    `wsl --manage Ubuntu --set-sparse true` (then `wsl --shutdown`) or by compacting
    it. Ask the developer before running either.

## Build status (2026-12-10, evening): everything before the developer's own tests

The developer asked for everything up to the manual tests, which they'll do later. All of
it is built, on `feat/bobo-voice`, **uncommitted**, and nothing is deployed or installed.

- **Agent** (`agent/src/PcHubAgent/Voice/`, `HearBoboCommand.cs`): mic capture, the
  ONNX wake word, endpointing, Whisper, `BoboPhrase`, `VoiceListener` (chime at the
  wake, `bobo.voice` events, `bobo.state`), and the commands `voice.setEnabled`,
  `apps.open` (allowlist only) and `clips.save`. `--hear-bobo --wav` now also transcribes
  and prints the command it would take.
- **Single-file publish fixed:** Whisper.net can't load its DLLs from inside the bundle.
  `PcHubAgent.csproj` target `KeepWhisperBesideExe` publishes `runtimes\` next to the
  exe. Checked with the installer's exact publish command.
- **Checked without a mic:** the published exe ran on Windows TTS clips:

  | Clip | Wake score | Heard | Command |
  | --- | --- | --- | --- |
  | "Bobo, pause the music." | 0.91 | right | `pause the music` |
  | "Bobo, turn the song volume up by twenty." | 0.93 | right | `turn the song volume up by 20` |
  | "Can you open YouTube, Bobo?" | 0.001 | | |
  | "I think we should push B site now." | | | ignored (no name) |

  Whisper took ~0.9 s each. The YouTube clip woke nothing: the name came last, with a
  falling tone, in TTS. Whisper did transcribe it. It split it into two sentences, which
  `BoboPhrase` now handles (with a test). **Check name-last on a real voice.**
- **GamingAutomation** (separate repo, uncommitted): a `save` pipe command that calls
  OBS `SaveReplayBuffer`. Compile-checked; **not rebuilt or restarted**.
- **Pi** (`backend/src/PcHub.Infrastructure/Voice/`):
  - `VoiceIntentParser` (pure; table tests);
  - `VoiceCommandRunner` (Spotify through `HubSpotifyToken`, which uses the last-used
    session and refreshes it; PC volume; Discord; battery; texts; clips today; clip
    that; open);
  - `BoboVoiceService` (moments on the PC state, an answer for 8 s and 16 s with texts;
    syncs the `boboVoice` setting to the agent every 5 s).
  - `PcStateResponse.Bobo` and the `HubSettings.BoboVoice` setting are new.
- **Screen:** moods `listening` and `thinking`; `BoboBubble` beside him on home and
  ambient (tapping its texts opens the missed list); `BoboToasts` in the stack when no
  bubble is on screen. The switch is Settings › Theme › Listen for "Bobo", under Show
  Bobo, with a line saying why it isn't listening.
- **Docs:** agent README "Voice" section and wire contract; `install-agent.ps1
  -VoiceModels <folder>` copies the models, and copies Whisper from GamingAutomation.
- **Tests:** agent 257, Pi 376 (90 new), screen 232. Lint has only the 6 old errors. The
  screen builds.

### First real-voice test (2026-12-10, ~20:35): the model is too narrow

- **Where:** `--hear-bobo 300 --record` run from the chat. A `--record` option and a
  per-second mic level readout were added. A crash at the first wake was fixed:
  `lastWake = TimeSpan.MinValue` overflowed. That was why the developer's own run "only
  worked once".
- **What was said:** the developer read 15 lines in ~40 s (14–55 s of the recording).
  Whisper (`whisper-cli -ml 1`) gives the word timings.
- **Result:** 3 wakes out of ~13 "Bobo"s, and **all 3 were "Bobo." said alone**.
  - Every "Bobo, \<command\>" scored ~0, not just under the line. So did "Hey/Okay
    Bobo, …" and "Clip that, Bobo".
  - Lowering the threshold can't fix that.
  - "Bobby, can you hear me?" and "I'm gonna grab some water" correctly scored 0.
- **The port is right:** openWakeWord in Python (`~/bobo-wake/stream_scores.py`) gave
  identical scores on the same audio.
- **The mic is fine:** speech at about −20 dB RMS against a −58 dB room, and peaks hit
  0 dB (clipping). The developer then set Windows input to 100, which is too hot;
  suggested ~70.
- **CPU:** 2.6% of one core.
- **Whisper:** right on everything but "mute me", which it wrote as "meet me". The parser
  now maps that (with a test).
- **Next:** retrain so the name works inside a sentence:
  - include the developer's real "bobo"s (cut from the recording, plus more);
  - `max_negative_weight` 500;
  - more steps;
  - positives followed by speech, if the trainer allows it.
- **Don't train while the developer is gaming:** it uses the GPU.

### Retrain with the developer's voice (2026-12-10, ~21:00)

- **Recordings:** a second one, `voice-test2.wav` in the session scratchpad, has 25
  scripted lines.
  - The old model woke on 1 of ~26 "Bobo"s.
  - Each phrase was found by silence and transcribed on its own.
  - The name was cut by syllable dips, giving 39 clean real "bobo"s. Noise and the
    "Bobby" line were dropped.
  - Each name was cut three ways: ending at the word, +80 ms and +160 ms, so a sliver of
    the next word is in.
  - The scripts are in the scratchpad: `cut2.py`, `real_features.py` and `retrain2.sh`.
- **Training:**
  - `~/bobo-wake/real_features.py real 50` augments the 117 clips ×50 and appends them to
    `positive_features_train.npy`. The original is kept as `*.synthetic.npy`.
  - `bobo.yml` now has `max_negative_weight: 500` (the old file is `bobo.yml.first`).
  - The first model is kept as `bobo_model/bobo.first.onnx`.
  - Run with `~/bobo-wake/retrain2.sh`; it logs to `retrain2.log`, which ends with
    `RETRAIN2-DONE`.
- **Whisper finding:**
  - With no prompt, "Bobo" came out as "bye-bye", "bubble", "Bubba" or "Pogo" about
    half the time.
  - The old prompt, a list of commands, made Whisper invent commands from keyboard noise
    ("Bobo, open Valorant.").
  - The prompt is now `"Bobo is my assistant's name. Bobo."`, which got the name right
    nearly every time; noise turns into just "Bobo.".
  - So the agent now drops a bare name quietly, as a missed wake.
  - The Pi also accepts the slips "paz", "clubs", "defen" and "meet me".
- **Result (21:12):** the new model woke on 12 of ~13 "Bobo"s in recording 1 (old: 3)
  and 22 of ~26 in recording 2 (old: 1). There were no false wakes on "Bobby", the water
  line, or minutes of typing and noise. These clips were in training, so a fresh live
  test is needed.
  - The new model is in `agent/src/PcHubAgent/bin/bobo-test/models/bobo.onnx`; the old
    one is `bobo.first.onnx`.
  - A bug in openWakeWord's `trim_mmap` (it strips ".npy" with `str.strip`) breaks a
    relative output path. `real_features.py` uses `abspath`.
- **Fresh live test (22:13, new lines it never trained on):**
  - **10 wakes for 12 "Bobo" lines.** By time: lines 1–4 got 3 wakes, 5–8 got 2,
    9–12 got 3, 13–15 got 2. So 1–2 were missed.
  - **0 false wakes** in ~35 s of free talk ("Bada bing", Valorant, texts), on "That
    was a good round, boys", or on "Bonobo".
  - Whether "Bob, are you coming tonight?" woke it isn't clear. Whisper (with the name
    prompt) wrote it "Bobo, are you gaming tonight?", so check that live.
  - Threshold 0.2 looks right. CPU ~2.5% of one core.
  - **Go: install the new model** (`agent/src/PcHubAgent/bin/bobo-test/models/bobo.onnx`
    is the one to use).
- **Was next:** re-score both recordings with the new model, using `--hear-bobo --wav` and
  `stream_scores.py`. Then the developer does a fresh live test. The recordings get
  deleted after.

### Installed and tried on the hub (2026-12-10, ~22:20): the developer's findings

All three were installed and deployed (uncommitted):
- the agent (`install-agent.ps1 -VoiceModels agent\src\PcHubAgent\bin\bobo-test\models`);
- GamingAutomation (`build.cmd` and the tray task);
- the Pi (`deploy.sh`).

"Mostly everything worked." To fix next, most important first:

1. **A second command right after the first is ignored or "confused".** "Pause" worked;
   "pause" again straight after did not. It feels laggy.
   - Investigate the `AfterCommand` quiet period (1.5 s), which phase the listener is in
     after Heard, and whether the detector's frames carry over.
   - Read the agent log in the developer's terminal: `%LOCALAPPDATA%\PcHubAgent\logs`.
     The app's shell can't see it.
   - Log the heard text at Information while testing.
2. **Failures are invisible.** Not understood or not heard: "it didn't do anything".
   - Show "Didn't catch that" for a Missed after a wake. The bare-name drop (added today)
     may hide too much.
3. **Colloquial phrasing.** "Max the song volume" wasn't understood. Get the heard text
   from logs, widen the parser (max, crank, kill the music, etc.), and add table tests.
4. **Replies: no speech bubble.**
   - Plain, readable text **right above Bobo** (above his eyes), not beside him.
   - The bubble was in a bad spot and its colour was poor.
   - Keep the toast for other pages.
4b. **New command: switch audio output.** "Switch to headphones" (or speakers, or any
   output by its label or name) should work.
   - The PC already supports it: `audio.setOutput` with `deviceId`, through
     `IPcService`. The outputs and their labels are in `PcStateResponse.Audio.Outputs`.
   - Add a `SwitchOutputIntent` that matches the spoken name against the labels and
     names loosely (headphones/headset, speakers, monitor), and give it table tests.
4c. **The developer wants everything the hub can do or tell as a command.** For
   example: what's playing, the time, the date, Discord health, outputs, power, display
   mode, clips, texts, battery.
   - Also: many more casual phrasings, and a **voice history** (heard text → intent →
     reply, kept locally on the Pi) to grow the phrasings from.
   - **DECIDED (developer, 2026-12-10): no LLM, nothing that costs money. Keywords.**
     - Ignore the sentence; find the **action word** (pause, play, skip, raise/lower/max,
       mute, switch, open, what's …) and its **specifics** (song/Spotify/music →
       Spotify, otherwise PC; "by N", "to N"; the output name; the app).
     - Each action has a table of synonyms ("max", "crank", "all the way up"…).
     - "Play" can only mean music on the hub.
     - Rewrite `VoiceIntentParser` around that: one action table, then slot readers.
       Keep the table tests and add the casual phrasings.
   - (Superseded proposal, kept for the record:) a hybrid.
     - Fast, offline rules for the common commands first.
     - For anything the rules don't match, an **LLM with tool calling**: the hub's
       actions as tools, and its state as context. It handles any phrasing and answers
       questions in natural language, which pairs with later text-to-speech.
     - Trade-offs: needs the internet, ~1 s more, a small cost per fallback, and the
       transcript leaves the house. **Ask the developer** before choosing.
     - Alternatives:
       - local sentence embeddings, matching the nearest example phrase (offline,
         flexible);
       - a local LLM on the PC (competes with games for the GPU).
5. **Bug: sad (droopy) face while music plays** with a low phone battery. Music must
   win over droopy in `pickMood` (`frontend/src/utils/bobo.ts`), and update its test.
6. **Future:**
   - **text to speech** for answers to questions only (not commands), with a nice,
     non-robotic voice, so he can answer mid-game;
   - **falls asleep** after ~10 min with no interaction on ambient.
7. The developer feels awkward saying "Bobo" now that it hears them. Nothing to fix;
   noted.

Done today, after the first test:
- `BoboPhrase` uses the previous sentence when the name comes last.
- The Whisper prompt is name-only.
- The Pi understands Whisper's slips "paz", "clubs", "defen" and "meet me".
- A bare "Bobo" is dropped quietly.
- `--hear-bobo --record` and a level readout.
- `KeepWhisperBesideExe`.
- The retrained model.

### Fixes for the findings (2026-12-10, ~23:00): built, tested, NOT installed or deployed

All uncommitted on `feat/bobo-voice`. Tests: agent 261, Pi 487, screen 232. Lint has only
the 6 old errors.

1. **Second command ignored.** The agent log of the 22:17–22:29 test had 30 wakes, and 9
   ended as a silent "no command". Three causes found and fixed in `VoiceListener` and
   `SpeechEndpoint`:
   - **The 5 s before a wake reached back into the previous command.** A quick second
     "Bobo, pause" was transcribed together with the first one. A bare "Bobo." then
     reused the old command through `BoboPhrase`'s "sentence before" rule. Now the
     before-window stops where the last command ended. `BoboPhrase` also never takes a
     sentence that already had the name in it, with 2 tests.
   - **The chime (`Speech On.wav`, 0.84 s) counted as speech** on the desk mic. A user
     who waited for the chime got cut off by the 800 ms quiet after it. Now sound during
     `Voice:ChimeEcho` (0.9 s) is only "maybe speech". If nothing louder follows, the
     command ends after 1.6 s of quiet instead. 2 tests.
   - **Any "Bobo" in the 1.5 s after an answer was dropped without a trace.** That is now
     300 ms. A wake also needs the score to drop below the line first, so one "Bobo"
     can't fire twice. An ignored wake is logged with why.
   - The log now has, at Information: the wake score, the full transcript, the command,
     and whether a miss was "just the name" or "no name heard".
2. **Failures are visible.** Every Missed now shows **"Didn't catch that"** for 4 s
   (`BoboVoiceService.MissedFor`), on home, ambient and the toast. A bare "Bobo" is no
   longer silent.
3. **Keyword parser (developer's decision, no LLM).** `VoiceIntentParser` was rewritten
   as one ordered action table, then slot readers:
   - each action has synonyms: max, crank, blast, pump, all the way up/down, half; kill
     the music, turn the music off; another song, play that again; fire up, bring up…;
   - "song/Spotify/music/track" means Spotify, otherwise the PC; "by N", "to N";
   - new commands:
     - `SwitchOutputIntent` ("switch to headphones", "use the speakers", "play it on the
       tv"). `VoiceCommandRunner.FindOutput` matches the label first, then the Windows
       name, and treats headphones/headset/earbuds as one kind, speakers as another, and
       monitor/tv/nvidia/hdmi as a third;
     - `PcMuteIntent` ("mute the PC/sound");
     - `VolumeQueryIntent` ("what's the volume");
     - `NowPlayingIntent` (from the PC's media);
     - `TimeIntent` and `DateIntent` (the Pi's local time);
     - `DiscordStatusIntent` (the connection, the call, muted or deafened);
     - `DisplayModeIntent` (second monitor on or off);
     - `LockIntent`;
     - `PowerIntent`: shut down, restart and goodnight are **understood but refused**
       ("Not by voice: use the Power page"). **Ask the developer** whether they want
       them by voice.
   - **Voice history:** `VoiceHistory` writes `voice-history.jsonl` in the Pi's data
     folder (gitignored, Pi only), with heard → intent → reply and ok. It keeps the
     newest 500. Read it with `ssh` and `tail` to grow the phrasings.
   - About 100 new table and runner tests in `BoboVoiceTests.cs`, plus 2 history tests.
   - "Max the song volume" already parsed under the old parser. The miss was probably
     Whisper's wording, which the new log line will show.
4. **Replies: no bubble.** `BoboBubble` is now `BoboCaption`:
   - plain text with a soft shadow, centred **just above his eyes**, inside the
     headphones' arc;
   - amber for "didn't catch that" or a failure;
   - at most 2 lines, with the heard text under it;
   - a texts answer shows the newest text only (tap for all; the toast still shows 3);
   - replies were shortened to fit: "3 texts from Mom", and "No output called "x"".
   - Checked at 800×480 in a throwaway preview, since deleted. Short answers sit inside
     the arc; a 2-line answer touches the headband. **Look at it on the real hub.**
   - The toast on other pages is unchanged.
5. **Music beats droopy** in `pickMood`, with its test.

### Second hub test (2026-12-10, ~22:53): Whisper drops the name

Installed and deployed at ~22:52. The developer: "play" took ~8 tries; "switch to
speakers", "crank the music", "what time is it" and "what's playing" did nothing. It felt
worse, and slower, with no way to see what was heard.

- **Cause, from the new log line:** Whisper wrote the command right but **left "Bobo"
  out** ("Play.", "Max the song volume." ×3, "Crank the music.", "What's playing?").
  `BoboPhrase` found no name, so it dropped each one as a false wake. The old 9-in-30
  silent misses were very likely the same thing.
- **Fix:** the wake word already heard the name, so with no name in the text:
  - nobody talking in the seconds before the name (`SpeechEndpoint.HasSpeech`) → the
    whole text is the command (`BoboPhrase.Command`);
  - someone talking → a second Whisper pass on just the audio from the wake on.
- **Slower:** the chime rule's long quiet (1.6 s) is now 1.2 s.
- **Seeing what was heard:** a miss now carries the transcript. The hub shows "Didn't
  catch that" with the heard text under it. Unknown commands say "I don't know that one",
  again with the heard text under it. The heard line is bigger.
- **"Spotify didn't do that"** on the first play was Spotify's `NO_ACTIVE_DEVICE`. Voice
  "play" now transfers playback to the PC's Spotify ("Computer"), or else the first
  device, and plays.
- Added "music up", "song down", "set the music to 60", "spotify to 30".
- **`docs/BOBO_COMMANDS.md`** lists every command and its key words, with a test run.
- Tests: agent 267, Pi 502, screen 232.
- Deploy note: in a Terminal tab, `bash` is WSL's and can't resolve
  `raspberrypi.local`, so run `deploy.sh` from Git Bash.

Installed and deployed at ~23:02 (agent 23:01, Pi 23:02). Still **uncommitted**.

### HAND-OFF (2026-12-10, ~23:15): third hub test, "working pretty good"

The developer stopped for the day (usage limit). They ran the test list in
`docs/BOBO_COMMANDS.md`: most commands worked. **Nothing is committed**: commit only when
the developer says.

**What's left, most important first:**

1. **Desktop audio drowns out "Bobo".** "Double Bobos" are sometimes needed, likely
   because music/game sound from the speakers reaches the Fifine desk mic. They want him
   more sensitive to his name. Options to weigh (ask before choosing):
   - echo cancellation: use the PC's own output (WASAPI loopback) as the reference and
     subtract it from the mic. Windows' built-in AEC through a "communications" capture
     stream, or the WebRTC AEC (`webrtc-audio-processing`);
   - retrain `bobo.onnx` with music and game audio mixed under the positives
     (openWakeWord's background augmentation). GPU: **never while they game**;
   - a lower `Voice:Threshold` only while music plays;
   - first, measure it: `--hear-bobo --record` with music on, and count misses.
2. **Snappier: the gap from listening to thinking is too long.** It is **not** the
   PC→Pi link (events are milliseconds). It's endpointing plus Whisper:
   - `EndSilence` 800 ms, plus the chime rule (1.2 s of quiet when the only sound was
     under the chime), then ~1 s of Whisper on ~5 s before + the command, plus a second
     pass when the name is missing and someone talked before it;
   - ideas: `EndSilence` ~500–600 ms; drop or shorten `ChimeEcho` (check with a
     recording whether the Fifine even hears the chime); transcribe less of the
     before-audio when the command clearly comes after the name; a smaller or faster
     Whisper setting.
   - Measure from the agent log: Heard Bobo → heard "…" timestamps.
3. **"Never mind" / "cancel" / "stop" must stop at once.** "Bobo, never mind", "Bobo,
   cancel" and **"Bobo, stop"** (also while he's listening or showing an answer) end the
   moment: stop listening, clear the caption, no "Didn't catch that". Add a `CancelIntent`
   on the Pi (never mind, cancel, stop, nothing, forget it, stop listening).
   - **DECIDED (developer, 2026-12-10): a bare "Bobo, stop" depends on the music.**
     - Music playing (`PcStateResponse.Media.IsPlaying`, or Spotify playing) → pause it,
       as today.
     - Nothing playing → cancel: stop listening, clear the caption, do nothing. "I'm not
       trying to talk to it."
     - "Stop the music" / "stop the song" always pauses. "Never mind" / "cancel" always
       cancel.
     - Needs a table test for each case, with the runner deciding from the state. Ideally the agent also ends
   endpointing early when the transcript is only that.
4. **"Are you sure?" for shut down, restart and lock.** Today shut down, restart and
   goodnight are refused, and lock runs at once. Wanted: Bobo asks "Are you sure?"; the
   developer answers "yes" / "no" (without saying "Bobo" again).
   - That needs a follow-up listen: after the question, the agent listens for a few
     seconds with no wake word, via a `voice.listen` command from the Pi or a flag on the
     reply.
   - Then the Pi does `IPcService.ShutDownAsync`, `RestartAsync`, `LockAsync` or
     `GoodnightAsync`.
5. **Talk back** (text to speech) through the PC speakers, so answers are heard: "Phone
   battery 41%", texts, etc. This was already in item 6 "Future" above: answers to
   questions, a nice non-robotic voice. Plan it; ask which voice, local (Piper or
   Windows) vs paid, and whether commands like "Paused" speak too.
6. **Caption placement:** move the text **above the headphones** (over the headband), not
   inside the arc above his eyes. In `BoboCaption.tsx`, change `bottom: 89%` to clear
   the band; the band top is ~60 px above Bobo's box at size 250. Check on the hub with
   `grim` (recipe in memory).
7. **Opening apps doesn't work.** Fine as future work. First check that
   `Voice:Apps` exists in the PC's gitignored `appsettings.Local.json`. With no list,
   nothing opens, by design. Don't print that file if it has paths the developer wants
   private.
8. **Phrasings:**
   - "half Spotify" wasn't understood (only "half volume"): make "half" + a song word
     mean the song at 50%;
   - the developer says they'd never say "hit play", "kill the music / kill it", "crank",
     "boost", "pump", "bump". They're harmless, so keep them, but don't add more slang:
     put effort into what they actually say (read `voice-history.jsonl` on the Pi).

9. **Hearts for a special person's texts.** When a text arrives from one special contact,
   Bobo gets little hearts floating around him for a while: a new mood or overlay, like
   the clip-saved "happy", with its own test in `pickMood` or `useBoboMood`.
   - **The repo is public: the contact's name must never be in git.** Store it on the Pi
     only, for example a gitignored hub setting such as `HubSettings.HeartContacts` in
     the data folder's `settings.json`, set from Settings.
   - Match it the way `VoiceCommandRunner.SentBy` matches texts.
   - The developer gave the name in chat; it's in Claude's private memory, not here.
   - Mind the spelling they gave.

**Done 2026-12-11 (built and tested, NOT installed, deployed or committed):**
- Item 3: `CancelIntent` (never mind, cancel, forget it, stop listening, nothing, no) and
  `StopIntent` (a bare "stop"). The runner pauses when the PC's media is playing, otherwise
  cancels. A cancel clears Bobo's moment at once and shows nothing. The agent doesn't end
  endpointing early for it yet.
- Item 6: the caption's bottom is computed from the band (`CAPTION_BOTTOM`, ~140% of his
  box). **Look at it on the hub.** A 2-line answer plus the heard line may reach the clock
  on home.
- Item 8: "half" is a volume word, so "half Spotify" sets the song to 50%.
- Item 9: `HubSettings.HeartContacts` (Pi settings file only, max 5). Settings › Theme ›
  "Hearts for texts from" picks from recent one-to-one senders (no typing on the hub).
  `isHeartSender` (whole-word match) triggers 30 s of floating hearts (`.bobo-heart`) on
  home and ambient. The developer still has to pick the contact there after deploying.
- Tests: Pi 520, screen 234.
- **New idea from the developer: a USB mic on the Pi**, so "Bobo, turn on my PC" works
  while the PC is off. Not started; see the chat answer of 2026-12-11.

**Done 2026-12-11, later (installed on the PC and deployed to the Pi; NOT committed):**
- **Apps:** `Voice:Apps` is now in the PC's gitignored `appsettings.Local.json` (a backup
  of the file from before is in that session's scratchpad). Entries: valorant
  (RiotClientServices `--launch-product=valorant --launch-patchline=live`, which goes
  straight into the game, or to sign-in), cs2 (`steam://rungameid/730`), deadlock
  (`steam://rungameid/1422450`), firefox, chrome, steam, discord (`Update.exe
  --processStart Discord.exe`), spotify, youtube, x, twitch. Steam starts itself for a
  `steam://` link. No "dead lock" alias: "lock" would win.
  - Parser: an open word plus an allowlisted name now wins over that name's own action
    ("open Discord" was Discord's status). Short names ("x", "cs") must match whole.
  - Idea, not built: read installed Steam games from `steamapps/appmanifest_*.acf`
    (name + appid) instead of listing them. The developer only wants it if it isn't more
    hand-written config.
- **Caption:** 113% of his box (measured on the hub through Chromium's debug port: the
  longest caption clears home's clock, and only the heard line touches the headband).
  Ambient's small clock fades while a moment shows. **Ambient not yet seen live.**
- **Do not disturb:** `DoNotDisturbIntent` saves `BoboVoice = false` and closes the mic.
  The screen re-reads settings when the PC reports listening off (`SettingsFollower` in
  `App.tsx`), so a later save can't turn it back on.
- **"Are you sure?" (item 4):** lock, restart, shut down and goodnight answer with a
  question (`VoiceReply.Confirm`). `BoboVoiceService` keeps a `PendingQuestion` for 12 s
  and sends the new agent command `voice.listen {id}`: the agent plays the chime, records
  without the wake word, and sends all of what was said back as heard or missed under that
  id. `VoiceIntentParser.ReadAnswer` reads yes or no; only a clear yes acts. "Bobo, yes"
  also answers, for when the PC can't listen. The question stays in the caption while he
  listens. **Not tried live yet.**
- Tests: agent 268, Pi 559, screen 234.

**Developer's test notes (2026-12-11, ~16:30) and what came of them (installed, deployed, NOT committed):**
- Worked: apps, "Are you sure?", stop/never mind, half Spotify, do not disturb, the
  ambient clock fade, "what's playing" under the clock.
- **Valorant still needs Play.** The Riot Client (`RiotClientServices.exe`) has Windows'
  compatibility flags "Run as administrator" and "Disable fullscreen optimizations"
  (HKCU AppCompatFlags\Layers). That's the UAC prompt every time, and likely why the
  launch arguments don't get through. Running as admin doesn't raise FPS. The developer
  will untick "Run this program as an administrator" and test again. If Play is still
  needed, the client may ignore the arguments when it's already running.
- **"Couple" woke him** (score 0.90; Whisper heard "Couple. Never mind."). It's a false
  wake to watch; "never mind" handles it.
- **Caption:** back above the headband (`CAPTION_BOTTOM` 138%) and drawn **in front of**
  Bobo (`z-10`). The headband used to cross the text, which was the complaint. A long
  caption that would leave the top of the screen (Bobo sits higher when the song bar
  shows) is nudged down (`TOP_MARGIN`). Home's small clock now fades while he talks, like
  ambient's. Checked with screenshots on the hub.
- **Hub pages by voice:** `NavigateIntent` (home, settings, music = `/media`) →
  `PcBoboMoment.Navigate` → `BoboNavigator` in `App.tsx` opens the page once.
  "Open Spotify" is still the app; "go to Spotify" is the music page.
- **Do not disturb back on:** the Pi checks the setting every 1 s (was 5 s).
- **Closing:** `apps.close {key}` and `browser.closeTab` on the agent. An app's windows are
  asked to close, then what's left is ended after 5 s. Process names come from the new
  optional `Process` field (set in the PC's local settings: valorant
  `VALORANT-Win64-Shipping, VALORANT`, cs2, deadlock, Discord) or else from `Path`.
  Closing a site, or "close this tab", presses Ctrl+W only if a browser is in front.
  "Close all Firefox tabs" closes Firefox.
- Tests: agent 270, Pi 582, screen 234.

### Spotify by voice: BUILT 2026-12-11 (deployed, not committed, not yet tried by voice)

- `ISpotifyCatalogService` / `SpotifyCatalogService`: search, `PlayItemAsync`,
  `SetShuffleAsync`, `SetRepeatAsync`, and `GetContextAsync` (the name of a playlist,
  album or artist URI).
- `SpotifyMatcher` (pure, table-tested): whole-name, contains, word overlap and
  letter-distance scores, with sound-alike spellings made the same (nite/night).
- Parser: `SpotifyPlayIntent(query, kind?, shuffle, artist?)`, `ShuffleIntent`,
  `RepeatIntent`, `WhatContextIntent`. Skip, back, output and volume phrasings still win
  ("play a different song", "play it on the speakers"); "play" alone still resumes.
- Runner: your playlists first (0.8 needed when the words didn't say "playlist"), then
  one search; below 0.55 it says it couldn't find it. Shuffle is set before playing; an
  album plays in order unless shuffled. No active device: it moves playback to the PC's
  Spotify and tries again.
- **Worried face:** mood `worried` while an answer has `isOk: false`. A gentler droop,
  the face a little smaller, and a short shiver.
- **Caption:** with headphones it sits high (138%) and the clock fades. Without them it
  sits lower (113%) and the clock stays, unless the caption reaches the clock (measured;
  `CLOCK_LINE` 64 px).
- Tests: agent 270, Pi 630, screen 236.

- **Test 2026-12-11 (evening):** Spotify, worried face, opening/closing apps, Deadlock,
  CS2 and DND all passed. Fixed after: the empty caption box sat over the small clock
  and ate the long-press (now `pointer-events-none`); holding the weather also opens
  settings. Valorant still stops at the Riot Client: the config matches Riot's own
  VALORANT shortcut exactly, so it's Riot's behaviour (likely when the client is already
  running in the tray). Next idea: Bobo talking back (TTS).

- **Valorant (2026-12-11):** VALORANT.exe is started by RiotClientServices with a hidden
  command line (Vanguard) and needs the client's sign-in tokens, so it can't be launched
  directly. Idea: after starting the client, call its local API (lockfile in
  `%LOCALAPPDATA%\Riot Games\Riot Client\Config\lockfile`; `POST
  /product-launcher/v1/products/valorant/patchlines/live`), the same call its Play button
  makes. Unofficial; waiting on the developer's OK to probe it.

### Plan: Bobo talks back (developer chose a small local voice, 2026-12-11)

- Engine: **Piper** (MIT, ONNX, ~20–60 MB voices, faster than real time on CPU). Runs in
  the PC agent next to Whisper; later on the Pi too (Piper runs on a Pi 4) for the
  Pi-mic hybrid.
- Voice: shortlist 3–4 Piper voices (en_US medium); the developer picks by ear from
  sample clips. A slight pitch/speed shift may suit Bobo's character.
- What he says: only `VoiceReply.Text` (already short), never the "heard" line. A
  setting to switch speech off; stays silent during do-not-disturb and when a game is
  in front (or quieter).
- Where it plays: PC default output (same as the listen chime). Ducks Spotify while
  talking, like it does for listening.
- **What he says vs. shows (developer, 2026-12-11):** once he talks, the hub caption
  is only for "didn't understand" (with what was heard). Done-it replies ("Opening
  Spotify", "Paused") show nothing and say nothing: the action is the answer. Answers to
  questions (battery, time, what's playing, which playlist) and failures are spoken.
  So each `VoiceReply` needs a kind: Answer (speak), Done (silent), Problem (speak),
  NotUnderstood (speak + caption).
- Riot local API confirmed working (lockfile + `GET /product-session/v1/external-sessions`
  listed valorant/live). Build: after starting the client, wait for the lockfile, then
  `POST /product-launcher/v1/products/valorant/patchlines/live`.
- **Voice chosen: Piper `en_US-ryan-medium`, length-scale 0.85** (about 15% faster than
  default; the developer liked this over ryan-high, bryce, john, norman, kusal, sam, alan).
  Bobo is a guy: male voices only. Get it with `python -m piper.download_voices
  en_US-ryan-medium` (piper-tts); the scratchpad copy may be gone.
- **Valorant: built, not yet tried.** `VoiceApp.RiotProduct` ("valorant", set in
  appsettings.Local.json); `Voice/RiotPlay.cs` waits for the lockfile and POSTs
  `/product-launcher/v1/products/valorant/patchlines/live`, retrying up to 90 s until it
  succeeds or the game runs. Log line "Pressed Play on valorant" means it worked.
- **Next session, build order for talk-back:**
  1. Agent: run Piper. Simplest durable option: the standalone `piper` Windows release
     (exe + onnx) installed by `install-agent.ps1` next to the agent, called per reply
     with `--length_scale 0.85 --output_file`, then played like the listen chime (duck
     Spotify meanwhile). Or Piper's ONNX directly via the ONNX runtime the wake word
     already uses (no extra exe, more work).
  2. Protocol: `voice.say` (text) Pi→agent, in both AgentProtocol.cs files.
  3. Pi: `VoiceReply` gets a kind: Done (silent, no caption), Answer and Problem
     (spoken, no caption), NotUnderstood (spoken + caption with what was heard).
     `BoboVoiceService.Answer` sends `voice.say` and shows a caption only for
     NotUnderstood (plus listening/thinking as now).
  4. Setting "Bobo talks" (on by default); silent during DND. Tests for each kind.
- Steps: 1) sample clips → pick voice; 2) `ISpeech` in the agent + Piper runner, model
  path in appsettings; 3) Pi sends `voice.say` with the reply; 4) setting + tests.

#### The plan it was built from

The goal is everything the music page can do: change playlist, play a song, play or
shuffle an artist or album.

What exists: `ISpotifyPlaylistService` (the user's playlists, `ChangePlaylistAsync`),
`ISpotifyPlaybackService` (play, pause, skip, seek, volume, `ToggleShuffleAsync`, restart,
devices, transfer), and `HubSpotifyToken` for a token without a browser. The scopes
already cover playing anything. Search needs no scope. Only "like this song" would need
`user-library-modify`, which means logging in to Spotify again.

Commands:
1. **Playlists:** "play my gym playlist", "switch to chill", "put on Late Night". Match
   against the user's own playlists by name: squashed letters, then word overlap, then a
   small edit distance, because Whisper misspells names. Then `ChangePlaylistAsync`.
   Reply: "Playing Late Night".
2. **Artist:** "play Kendrick", "shuffle Frank Ocean". Spotify search `type=artist`, play
   the artist's context URI; "shuffle" sets shuffle on first.
3. **Album:** "play the album Blonde", "shuffle the album Blonde". `type=album`.
4. **Song:** "play Nights by Frank Ocean", "play the song Pink + White". `type=track`,
   play the track URI.
5. **Shuffle and repeat:** "shuffle on/off", "repeat this song", "repeat off". Shuffle
   needs a set-state call (today there's only a toggle); repeat is
   `PUT /me/player/repeat?state=track|context|off`.
6. **Questions:** "what playlist is this" (the current context's name).
7. Maybe later: "add this to my queue", "like this song" (needs a new login).

Parsing: today any "play" means resume (and "play something by drake" is a test that
expects that). New rule: "play" plus words that aren't filler ("it", "the music", "again",
"next song") becomes `PlaySomethingIntent(query, kind?, shuffle)`. The words "playlist",
"album", "artist", "song" or "by" pin the kind. With no kind, try the user's playlists
first (a good match wins), then one search with `type=artist,album,track`, and pick the
best name match. Keep "play" alone and "play the music" as resume.

Pieces:
- `ISpotifySearchService` plus `GET /v1/search`, with a JSON guard like the other calls;
- `PlayContextAsync(uri)` / `PlayTracksAsync(uris)`; `SetShuffleAsync(bool)`; `SetRepeatAsync`;
- a `SpotifyMatcher` (pure, table-tested) for names;
- parser and runner cases with fakes.

Replies say what was picked ("Shuffling Kendrick Lamar"), so a wrong pick shows at once.
Still needs a device: reuse voice "play"'s transfer to the PC's Spotify.

Do it in one session; test with the developer's real playlist names (read them through
the API on the Pi; don't put them in git).

**Cleanup still owed (ask first):** the recordings in the old session's scratchpad;
`~/bobo-wake/data` (17 GB) in WSL; the WSL vhdx and `.wslconfig` memory setting.

**What `~/bobo-wake` holds (measured 2026-12-10; ~25 GB in all):**

| Piece | Size | Can it come back? |
| --- | --- | --- |
| `data/openwakeword_features_ACAV100M_2000_hrs_16bit.npy` | 17 GB | Yes: a public download from Hugging Face (`download.sh`), about an hour |
| `venv` (PyTorch and the rest) | 5.9 GB | Yes: `setup.sh` |
| `bobo_model` (the models plus the training features made from the developer's voice) | 1.6 GB | Partly: the features can be remade from `real/`; the models are the work itself |
| `data/` other (validation set, voice generator, room sounds, background) | ~450 MB | Yes: `download.sh` |
| `real/` (the developer's own "Bobo" clips) | 4.6 MB | **No**: it would mean recording again |
| scripts and `bobo.yml` | tiny | In this doc's notes; keep them |

**Decision with the developer (2026-12-10):**
- Keep it all until item 1 (desktop audio) is settled, because a retrain with music
  under the voice needs all of it.
- If item 1 is solved without retraining (echo cancel or a threshold), delete the 17 GB
  file and `venv`. Keep `real/`, `bobo_model/*.onnx`, the scripts and `bobo.yml`.
- `real/` and the recordings are the developer's voice: never commit them, and don't
  delete them without asking.

Cleanup still owed:
- delete the recordings in the scratchpad;
- `rm -rf ~/bobo-wake/data` (17 GB);
- ask about the WSL vhdx and the `.wslconfig` memory setting.

### Before the manual tests (needs the developer's OK; each changes the real setup)

1. Copy the models to a folder on Windows. `bobo.onnx` comes from
   `~/bobo-wake/bobo_model/` in WSL. `melspectrogram.onnx` and `embedding_model.onnx`
   come from openWakeWord's `resources/models`; copies are in the session's scratchpad
   `models\` (temporary). Then, **in the developer's own terminal** (the app's shell
   sees a private `%LOCALAPPDATA%`):
   `.\agent\install\install-agent.ps1 -VoiceModels <that folder>`.
2. Optionally add `Voice:Apps` (README example) to the gitignored
   `appsettings.Local.json`, then reinstall.
3. GamingAutomation: `build.cmd`, then `schtasks /Run /TN "GamingAutomation - Tray"`.
4. Pi: `bash deploy/deploy.sh`.

### The developer's manual tests

1. `PcHubAgent.exe --hear-bobo 120 | Out-Host` from `%LOCALAPPDATA%\PcHubAgent\bin`.
   Say "Bobo" 30 times: normal, quiet, fast, mid-sentence, and name last ("clip that,
   Bobo"). Note the scores and pick `Voice:Threshold`, trying 0.1–0.3. If many are
   missed, retrain (Spike status, "Next session" 2).
2. **False wakes:** leave it on through ~30 min of Discord chat and a match, and count
   chimes. CPU should stay around a percent of one core (it prints this).
3. On the hub, one at a time, watching the bubble:
   - "Bobo, pause" / "play" / "skip" / "go back";
   - "Bobo, turn the volume up" (the PC's, +10); "…volume to 40"; "…raise the song
     volume by 20" (Spotify's);
   - "Bobo, mute me" / "unmute" / "deafen" / "undeafen" (in a call);
   - "Bobo, what's my phone battery"; "…any texts from <name>"; "…how many clips today";
   - "Bobo, open youtube" (with the allowlist); "…open notepad" (should refuse);
   - "Bobo" alone; something he doesn't know ("Bobo, what's the weather").
4. **"Clip that" in a real Discord call:** "Bobo, clip that". OBS saves, the clip toast
   names it, and Discord mutes only during naming.
5. Turn Settings › Listen for "Bobo" off: within ~5 s the mic closes (Windows' mic icon
   goes) and "Bobo" does nothing. Turn it back on.
6. Open another page (Settings) and say a command: the answer comes as a toast.
7. CPU in Task Manager during a match with voice on.

## Order of work (each slice is verified on the real PC and Pi before the next)

1. **Spike: the wake word.** Train `bobo.onnx` in WSL, run it in .NET behind
   `--hear-bobo`, record the developer's samples, pick a threshold. **Measure:** misses out
   of 30 deliberate "Bobo"s, false wakes in 30 min of Discord chatting and a match, and
   CPU. Go/no-go with the developer; the fallback above if no.
2. **Agent voice pipeline:** ring buffer, wake, chime, endpointing, Whisper, the "bobo"
   check, `voice.*` events. Pi passes them to screens; Bobo shows listening/thinking and
   the raw transcript. No commands yet.
3. **Pi commands:** parser, the Spotify token service, battery, texts, clips today, replies.
4. **PC commands:** PC volume, Discord, `apps.open` with the allowlist, `clips.save` plus
   the GamingAutomation change.
5. **Settings toggle, docs** (agent README "Voice", roadmap §1), `install-agent.ps1`.

## Tests

- Agent: ring buffer, endpointing on synthetic audio, finding and cutting "bobo"
  (before, after, near misses, absent), allowlist lookup, the pause during clip naming.
- Backend: the parser table (every phrasing above and some that must be `unknown`), the
  runner against fakes, folding `voice.*`.
- Frontend: mood priority with the new moods, reply timing.
- `dotnet test agent`, `dotnet test backend`, `npm test`; new code lint-clean.

## Verify

`--hear-bobo` numbers from the spike; then on the hub, screenshots of listening,
thinking and a reply; each command once for real; "clip that" in a real Discord call (the
mute holds only through naming). Check CPU in Task Manager during a match with voice on.
**Don't test the mic while a game is running** unless the developer is the one playing.
Nothing is merged until the developer has tried it.

## Decisions (developer, 2026-12-10)

1. **Replies:** a **speech bubble next to Bobo** on home and ambient; a **toast** in the
   one stack on other pages or with Bobo off.
2. **Plain "volume" means the PC's master volume, always.** "Bobo, can you turn the
   volume up?" changes the PC, whether or not a song is playing. Only when the words say
   so does it go to Spotify: "song volume", "Spotify volume", "the music". "Volume of my
   computer" / "PC volume" is explicit PC. Amounts as said ("by 20", "to 40"); a bare
   up/down is a fixed step (10).
3. **The chime plays right at the wake word** (instant feedback). The spike measures how
   often a false wake chimes.
4. **Listening is on by default**, with Settings › Bobo › Listen for "Bobo" to turn it
   off.
