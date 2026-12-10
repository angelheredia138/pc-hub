# PC Hub — Clips on the Hub (toasts, thumbnails, star, retry/undo, whisper on the Pi)

Read `prompts/13-pc-hub-roadmap.md` first. This item spans **three projects**: this repo
(Pi backend, frontend, PC agent) and the developer's separate **GamingAutomation** tray
app on the PC (`C:\Users\hered\GamingAutomation`, repo `angelheredia138/gaming-automation`).

## What the developer asked for

- "a way to see the clips that I've just clipped, or like a confirmation on there that says like clip saved, like a little toast"
- "if we could show the thumbnail of the clip too thatd be great! they should follow the same toast notification style i already have in the app"
- "love the idea of see what clips have just been saved, starring, retry/undo is cool, not sure about keep, keep should just be the default"
- "listening. discord muted isnt too necessary, but i like the idea of the countdown"
- "i like the idea of fully moving whisper to the pi, how would that work? my microphone is relayed to it?" (answer below: no, the PC records and sends a few seconds of audio)
- "lets try all of these out before committing this feature": **nothing is committed in
  either repo until the developer has tried all of it.**

## What already exists (built 2026-12-09, NOT committed)

### GamingAutomation (the PC tray app)

One C# file, `GamingAutomation.cs`, compiled by `build.cmd` with the **.NET Framework
csc (C# 5 only)**: no `?.`, `$""`, `nameof`, `out var`, expression-bodied members or
tuples. No NuGet, no extra references. It runs **elevated**, started by the Scheduled
Task `GamingAutomation - Tray`. `build.cmd` stops it and rebuilds; then
`schtasks /Run /TN "GamingAutomation - Tray"` starts it again. Log:
`GamingAutomation.log` next to the exe.

Already there:
- `ClipWatcher` watches OBS's recording folder (`D:\shadowplays\NEW 120 REPLAY BUFFERS`
  here). A new `Replay*.mp4` means OBS started saving: ding. When OBS lets go of the file
  it's saved; "clip saved: … (581 MB, 23 s)". Big clips take ~25 s to finish.
- **Clip naming by voice** (`ClipNamer`, `MicRecorder`, `Whisper`, `DiscordMute`): right
  after the ding it records OBS's mic over WASAPI with a small voice detector (waits up to
  `ClipNameWaitSeconds`=3 for speech, stops after ~0.9 s of quiet, max 8 s), then runs
  whisper.cpp (`tools\whisper\bin\Release\whisper-cli.exe` + `tools\whisper\models\ggml-base.en.bin`,
  ~1.5 s on the i5-13400F at below-normal priority, 4 threads), cleans the text
  ("…period" ends a name; "cancel" keeps the name), waits for the save, and renames to
  `Replay <date> - <name>.mp4`. Two high notes when a name is heard; Windows' SAPI voice
  reads it back. Settings in `GamingAutomation.ini` ("Clip naming by voice" section,
  including a VALORANT word list as the whisper prompt). CLI: `GamingAutomation.exe nametest`.
- The developer confirmed naming works in game. **Discord mute is unverified** (never
  tested while in a call).

**Don't test the mic while a game is running** (check the log for `game detected`
without a later `game closed`): a test ding lands in the developer's headset mid-match.

### PC agent (this repo, branch `feat/clip-naming-mute`, uncommitted)

- `agent/src/PcHubAgent/Local/`: `LocalBridge` (named pipe `\\.\pipe\PcHubAgent.Local`,
  `CurrentUserOnly`, line protocol `mute` / `unmute` / `ping`), `SelfMuteHold` (mutes
  only in a call and only if not muted; undoes only what it did; ends on disconnect or
  after 20 s), `DiscordSelfMute` (goes through `AgentCommandHandler` like the hub's Mute
  button). Registered in `Program.cs`. Tests: `SelfMuteHoldTests` (7). Agent README has a
  "Local pipe" section. Installed on the PC with `install-agent.ps1`; `ping`/`mute` verified.

## The design (agreed in outline; confirm details with the developer)

### Data flow

```
GamingAutomation ──pipe (JSON lines, long-lived)──▶ PcHubAgent ──existing wss link──▶ Pi backend ──▶ kiosk
        ▲   clip events, audio to transcribe               │  clips.state (+ thumbnails)      │
        └──────────── star / retry / undo commands ◀───────┴──────────── POST /api/pc/clips/… ┘
```

1. **Pipe becomes a session.** GamingAutomation keeps one connection open (reconnects if
   the agent restarts), sends JSON-line events, and reads commands back. Keep `mute` /
   `unmute` working (or fold them into the JSON protocol and update both ends together).
   Events, roughly: `clip.saving {id, path, game, startedAt}`,
   `clip.listening {id, waitMs, maxMs}`, `clip.speech {id}` (talking started; countdown
   stops), `clip.heard {id, name|null}`, `clip.named {id, name, path}`,
   `clip.saved {id, bytes}`, `clip.failed {id}`, `clip.starred {id, starred}`. On
   (re)connect GamingAutomation sends its recent list (scan the clip folder for the newest
   ~20 `Replay*` files) so the hub survives restarts of either side.
2. **Agent** keeps the last 20 clips (in memory), makes a **thumbnail** for each saved
   clip with `Windows.Storage.StorageFile.GetThumbnailAsync(ThumbnailMode.VideosView)`
   (small JPEG, base64, like `MediaStateDto.ArtworkJpeg`), and publishes a whole-section
   `clips.state` event (same seq rules as `audio.state`/`media.state`, in the snapshot
   too). Pi commands `clips.star` / `clips.undoName` / `clips.retryName` are forwarded down
   the pipe; the response says whether GamingAutomation is connected.
3. **Pi backend:** mirror the DTOs in `PcHub.Infrastructure/Discord/AgentProtocol.cs`
   (the contract is duplicated on purpose; change both), fold into `AgentStateStore`, and
   add session-gated `POST /api/pc/clips/{id}/star|undo-name|retry-name`.
4. **Frontend:**
   - **Clip toast**, in the **same style as `MessageToast`** (w-80, `bg-black/85`,
     rounded-xl, gray-700 border, ✕, `toast-shell`/`toast-in`/`toast-leave`, the
     `toast-countdown` bar). States: "Say a name…" where the **countdown bar runs the 3 s
     wait** (the developer liked the countdown; skip any "Discord muted" badge); then
     "Listening…" while talking; then **thumbnail + name** ("Heard: jett ace on haven")
     with **Retry** and **Undo** buttons. No "Keep": doing nothing keeps the name, and the
     toast fades. A clip that's saved without a name shows the thumbnail and time. A failed
     save is a red toast. Decide with the developer where it sits relative to Discord and
     phone toasts.
   - **Clips tile and sheet** (like the Audio sheet): recent clips with thumbnail, name (or
     time), game, size, a **star** toggle, Retry and Undo. Tile visible by default and in
     Settings › Tiles.
5. **Retry** (from the toast or the sheet): GamingAutomation listens again (ding, Discord
   mute, countdown on the hub), then renames from the clip's *original* name. **Undo**
   renames back to the original `Replay <date>.mp4`. GamingAutomation must remember each
   clip's original name and tell the watcher to ignore its own renames
   (`ClipWatcher.Ignore`), or a rename dings as a new clip.

### Decisions (2026-12-09)

- **Star = move to a `Starred` subfolder** of the clip folder (unstar moves it back).
  GamingAutomation must `ClipWatcher.Ignore` its own moves, and the recent-list scan on
  (re)connect covers `Starred\` too so starred clips stay on the hub.
- **Clip toast sits top-right, under the weather** (its own corner: Discord toasts are
  top-left, phone texts top-centre).
- **Whisper on the Pi: build it and benchmark** `base.en` and `tiny.en` first.
- **Pi cleanup approved:** `~/old-spotify-controller-leftovers/`, `~/.rustup` + `~/.cargo`,
  VS Code, Firefox, `apt clean`, the old 6.12.20 kernel. The smaller items were not asked.
  **Done 2026-12-09:** 93% → 50% used (6.8 GB free). The `. "$HOME/.cargo/env"` lines
  were removed from `~/.profile` and `~/.bashrc` (`.bak` copies kept); `~/.vscode`,
  `~/.config/Code` and `~/.mozilla` went with the apps.

### Whisper benchmark (2026-12-09)

whisper.cpp `45acbba` built on the Pi in `~/whisper.cpp` (cmake from apt, `-j 3`, nice 19,
~15 min), models `base.en` and `tiny.en`. Samples: two SAPI-voiced 16 kHz mono phrases
(3 s "Jett ace on Haven, period."; 6 s "One versus five clutch with the Operator on
Lotus, awesome clip, period."), the real prompt (`Clip name. VALORANT, <ClipNameWords>.`),
`-t 4 -l en -nt -np`, Pi runs at nice 19. Wall time per run, warm:

| Where | Model | `-ac` | 3 s phrase | 6 s phrase | Text |
| --- | --- | --- | --- | --- | --- |
| PC (i5-13400F) | base.en | default | 1.2–1.5 s | 1.3 s | all correct ("Jet" for Jett) |
| Pi 4 | tiny.en | default | 6.7 s | 7.2 s | "Jetcase", "AwesomeClip" |
| Pi 4 | tiny.en | 512 | 3.4 s | 3.8 s | correct, "1 v5" |
| Pi 4 | base.en | default | 15.3 s | 17 s | correct |
| Pi 4 | base.en | 512 | 7.1–8.1 s | 8.9–9.9 s | correct |

`-ac 512` (≈10 s of audio context, enough for the 8 s recording cap) halves the time
without hurting these samples. The PC's 5.1 s run in the log (18:24) was a one-off.

**Decision: whisper stays on the PC.** `~/whisper.cpp` was removed from the Pi again
(cmake stays installed). Skip the audio-over-the-pipe part of the design.

### Whisper on the Pi

The **mic stays on the PC**. GamingAutomation records as now, downsamples to 16 kHz mono
16-bit (≈32 KB/s, ~100–250 KB per name, under the link's 1 MB message cap even as
base64), hands it to the agent over the pipe, the agent sends it to the Pi, the Pi runs
whisper.cpp and answers with the text. **Fallback:** if the agent/Pi is unreachable or
takes longer than ~10 s, transcribe on the PC as today. Keep the prompt (game name +
`ClipNameWords`).

**Measure before building on it.** Pi 4 (4 GB): expect roughly 3–8 s per name with
`base.en` (PC: 1.5 s). Try `tiny.en` (75 MB) and a smaller audio context (`-ac`) for
short clips, and run it at low priority so the kiosk doesn't stutter. If it's too slow,
keep transcription on the PC; the hub features don't depend on where whisper runs.
Building needs `cmake` (apt) plus a whisper.cpp clone and a model. Ask before installing.

### Pi disk space (checked 2026-12-09: 15 GB card, 93% used, ~1 GB free)

Nothing has been deleted. Candidates, biggest first; **confirm each with the developer**:

| What | Size | Notes |
| --- | --- | --- |
| `~/old-spotify-controller-leftovers/` | 2.8 GB | Kept after the rename (item 20, verified 2026-12-05). `temp-build/` 1.7 GB and `playback-controller-no-node-modules.tar.gz` 1.1 GB are the bulk; `app/` is 13 MB |
| `~/.rustup` + `~/.cargo` | 2.1 GB | A Rust toolchain; nothing in `deploy/` uses it. Possibly installed once to build a Python wheel for ancs4linux; pip normally gets prebuilt aarch64 wheels |
| VS Code (`code` package) | 440 MB | Not used by the kiosk |
| `~/.nvm` (Node 16 and 18) | 312 MB | The frontend is built on the PC (`build-for-pi.sh`/`deploy.sh` run there) |
| Firefox | 265 MB | The kiosk is Chromium |
| apt cache (`sudo apt clean`) | 129 MB | Safe |
| Old kernel 6.12.20 images and headers | ~100+ MB | Keep the running kernel (`uname -r`) |
| Smaller: VLC, rpi-imager, pocketsphinx, python3-mypy, `gh`, `~/Bookshelf` | ~250 MB | RealVNC too, unless the developer uses VNC |

Don't touch `~/pc-hub/` (`data/`, `contacts/`, `appsettings.Production.json`),
`~/.local/share` (likely the ancs4linux install), Chromium, or anything Bluetooth.

## Built (2026-12-09, NOT committed in either repo)

- **GamingAutomation:** `ClipBook` (each clip's state, keyed by its original name;
  rename, undo, star = move into `<clip folder>\Starred`, all through `ClipWatcher.Ignore`
  so our own moves don't ding) and `HubLink` (long-lived JSON pipe session, reconnects
  every 5 s, hello with the newest 20 from the folder and `Starred\`). `ClipNamer` reports
  listening/talking/transcribing and gained `Retry`. The mute keeps its own short plain-text
  connection (`DiscordMute`, unchanged). `ClipsOnHub=true` in the ini. Compiles with csc 5.
- **Agent:** `LocalBridge` now serves up to 4 connections and tells a JSON clip session
  from a mute connection by the first line; a connection only undoes a mute it started.
  `ClipLink` (session + commands, 10 s answer), `ClipBoard` (newest 20, thumbnails via
  `WindowsClipThumbnails`, 3 tries), `ClipCommandHandler` (`clips.star|undoName|retryName`,
  error `CLIPS_UNAVAILABLE`). `JpegShrinker` shared with the media artwork. Tests: 220.
- **Backend:** contract mirrored; `AgentStateStore` folds `clips.state`, keeps thumbnails
  like the artwork (`/api/pc/clips/{id}/thumbnail?v=`), clears naming when the link drops.
  `POST /api/pc/clips/{id}/star?value=`, `/undo-name`, `/retry-name` (409
  `PC_CLIPS_UNAVAILABLE` with GamingAutomation's words). `clips` added to `KnownTiles`
  (saved settings get it appended, visible). Tests: 275.
- **Frontend:** `ClipToasts` (app-wide, top right under the Discord dot), `ClipsSheet`,
  Clips tile (Clapperboard; lit while GamingAutomation is connected, pulses while a clip
  is busy), `utils/clips.ts` (+ tests). Tests: 189; lint has only the 6 old errors.
- **Deployed:** Pi backend + frontend (19:01). The agent and GamingAutomation weren't
  reinstalled yet because VALORANT was running.

## After the first real clips (2026-12-09)

- **Fixed:** GamingAutomation's pipe was opened synchronously, so its first clip message
  waited forever behind the ReadLine waiting for commands (Windows serialises synchronous
  I/O on one handle) and held up the clip watcher. Now `PipeOptions.Asynchronous` plus an
  outbox with its own writer thread. Second clip worked end to end (mute, name, rename,
  toast on the hub).
- **Changed (developer's call):** every popup (clips, phone texts, Discord messages) is now
  one stack at the top centre with one look: `components/toasts/ToastStack.tsx`
  (`ToastStackProvider`, `ToastSlot`, `ToastCard`). The top-right clip toast covered the
  song title on the idle screen. The in-call Discord tile lost its logo (buttons spilled out).
- **Changed:** `ClipNameReadBack=false` in the ini: the hub shows the name instead.



1. Show this plan; get answers on **star**, **toast placement**, and **whether to install
   whisper on the Pi**; **stop for approval**.
2. Pi disk cleanup (only what the developer approves), then the whisper benchmark on the Pi.
3. Pipe protocol in both GamingAutomation and the agent; then the agent's clips tracker
   and thumbnails; then the backend; then the frontend.
4. Tests: agent (pipe protocol parsing, clips tracker, seq), backend (store folding,
   endpoints), frontend (pure helpers/reducers). Keep new code lint-clean.
5. Deploy (`bash deploy/deploy.sh`), reinstall the agent (`agent/install/install-agent.ps1`),
   rebuild GamingAutomation (`build.cmd`, then start its task). Verify on the Pi with
   screenshots, then one real clip end to end (when no game is running, or ask the
   developer to clip one). Also verify the **Discord mute in a real call**.
6. **No commits** until the developer has tried it. Then the usual: feature branch,
   developer says when to merge. GamingAutomation commits to its own repo (`main`, no PRs
   there either unless asked).
