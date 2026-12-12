# PcHubAgent

The Windows-side half of the hub: the Pi's one link to the PC. It relays Discord call
control, and the PC's own audio and media:

- **Discord.** It is the **only** component that talks to Discord: it connects to the local
  Discord client over its IPC pipe and relays call state and commands to the Pi.
- **Audio.** The outputs, which one is the default, the master volume, and a per-app
  mixer, through Windows Core Audio. See [PC audio and media](#pc-audio-and-media).
- **Media.** What's playing in any app (Spotify, YouTube in a browser, …), through
  Windows' media sessions, with play/pause and skip.
- **Power and display.** Lock, restart and shut down; and detaching the second monitor
  for gaming. See [Power and the second monitor](#power-and-the-second-monitor).
  (Turning the PC *on* is done by the Pi alone, with Wake-on-LAN.)

(It was called DiscordAgent until 2026-12-05. `install-agent.ps1` moves an old install,
including the Discord grant, over to the new name.)

```text
Raspberry Pi                                  Windows PC
┌────────────────────────┐                    ┌──────────────────────────┐
│ Chromium kiosk (React) │                    │  Discord desktop client  │
│          ↕  REST + WS  │                    │          ↕ named pipe    │
│ PcHub.Api              │ ←─── LAN WS ─────  │  PcHubAgent (.NET 8)     │
└────────────────────────┘   agent dials out  └──────────────────────────┘
                             bearer token
```

The agent **dials out** to the Pi. The PC exposes no listening port, so there's no
firewall rule to add. All reconnect logic lives here: to the Pi with 1–30 s jittered
backoff, and to Discord no more than once every 30 s (Discord allows two connections per
minute).

See [`docs/DISCORD_FEASIBILITY.md`](../docs/DISCORD_FEASIBILITY.md) for why it works this way.

## Setup

1. **Create a Discord application** at <https://discord.com/developers/applications>, using
   the Discord account you take calls on. The RPC scopes work only for the application's
   owner. Under **OAuth2**, add the redirect `http://127.0.0.1`.
2. **Generate an agent token** of at least 32 random characters. In PowerShell 7:
   `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(36))`.
   Any password generator also works; use only letters, digits and `-_.~+/=`.
3. **On the Pi, after `setup-pi.sh`**, enable Discord control. Pipe the token in so it
   stays out of your shell history:

   ```bash
   echo "<agent token>" | sudo bash ~/pc-hub/setup-discord.sh
   ```

   This script:
   - generates a self-signed certificate on the Pi (its private key never leaves the Pi);
   - adds an HTTPS endpoint on `:5001` for the agent, with the kiosk keeping
     `http://…:5000`;
   - enables Discord with `RequireHttps`, through a root-only systemd drop-in that holds
     the token;
   - prints the agent URL and the certificate fingerprint.
4. **Create `src/PcHubAgent/appsettings.Local.json`** on the PC. It's gitignored, and it
   holds every secret:

   ```json
   {
     "Discord": { "ClientId": "<application id>", "ClientSecret": "<client secret>" },
     "Pi": {
       "Url": "wss://raspberrypi.local:5001/api/discord/agent",
       "AgentToken": "<same token>",
       "CertificateSha256": "<fingerprint printed by setup-discord.sh>"
     }
   }
   ```

   The agent accepts exactly that certificate and nothing else, so the hostname in `Url`
   doesn't need to match the certificate. A DHCP address change doesn't break the link
   while `raspberrypi.local` resolves.
5. **Install** from a normal (non-elevated) PowerShell, signed in as the Windows user who
   runs Discord:

   ```powershell
   .\agent\install\install-agent.ps1
   ```

   This publishes a self-contained exe to `%LOCALAPPDATA%\PcHubAgent\bin`. On the first
   run it also authorizes: **approve the dialog that appears in Discord**. Then it
   registers a Scheduled Task that starts the agent at logon and restarts it on failure.
   To remove everything: `install-agent.ps1 -Uninstall [-Purge]`.

It's a Scheduled Task and not a Windows Service on purpose. Services run as `LocalSystem`
in session 0, while Discord's pipe belongs to your own logon session, so a service
can't open it.

## Requirements and known limits

- **Rings are seen two ways.** The main one is Discord's desktop notification for a call
  (`NOTIFICATION_CREATE`). Discord sends none while its window is **focused** (seen live,
  2026-11-28) or on **Do Not Disturb** (verified live, 2026-11-27). As a fallback, the
  agent remembers the last 20 DM and group channels you've had a call in
  (`%LOCALAPPDATA%\PcHubAgent\known-call-channels.json`) and watches them for someone
  joining voice. A call starting there rings the Pi whether Discord is focused or not.
  A caller in a channel you've never had a call in is still missed while Discord is
  focused or on Do Not Disturb, until the first call there teaches the agent the
  channel. The fallback also rings the Pi on Do Not Disturb for known channels, even
  though Discord itself stays quiet.
- **Being rung into a call that's already going is invisible.** Discord announces a call
  only when it *starts*. Being rung back in after leaving, or a member pressing **Ring**
  later, sends third-party apps nothing at all, whether Discord is minimized or focused.
  *(Verified live, 2026-11-27.)* Instead, the Pi keeps a **"Call in progress · Join"**
  chip for any DM or group call you left, missed or ignored, until the last person
  leaves it.
- **There's no real decline.** Discord's RPC can only join and leave calls. The one real
  decline is a REST call made with your own user token, which is self-bot automation
  and against Discord's terms. The Pi's **Ignore** mutes Discord's ringtone on the PC
  instead (see below); the caller still hears it ringing.
- **A ring Discord stops by itself, or one dismissed on the PC, sends no event.** Discord
  rings for about 30 s (measured 30.1–31.5 s, for DM and group calls alike), so the Pi
  drops the ring after `Discord:IncomingCallTimeout` (33 s). Everyone leaving the call
  *is* detected, within milliseconds.
- **Only one app can change Discord voice settings at a time.** Stream Deck, Touch Portal
  and similar RPC tools take that lock, and the Pi then reports
  `DISCORD_VOICE_SETTINGS_LOCKED`.
- **The RPC scopes rely on an undocumented exemption for the application's owner.** If
  Discord withdraws it, the Pi reports `scopeRevoked` instead of crashing.
- **The agent ⇄ Pi link is TLS, pinned to the Pi's own certificate.** If the Pi's
  certificate is regenerated (by deleting `data/tls/` and rerunning
  `setup-discord.sh`), update `Pi:CertificateSha256` and rerun the installer. Until then
  the agent logs a certificate mismatch and keeps retrying. The browser-facing API is
  still plain HTTP on the LAN, behind the Spotify session cookie, exactly like the
  Spotify endpoints.
- **Rotating the token:** rerun `setup-discord.sh` on the Pi with the new token, update
  `Pi:AgentToken` and rerun the installer.

## How "Ignore" silences the PC

Discord is a Chromium app, and its audio is split by process. The ringtone, message pings
and join sounds play from Chromium's audio service, a `Discord.exe` started with
`--utility-sub-type=audio.mojom.AudioService`. Call voice comes from the renderer, where
Discord's voice engine runs. Ignore mutes only the audio service's sessions, on every
output device, the way Volume Mixer's per-app mute does. So it works mid-call without
touching the call.

- **Unmuted when sound matters again:** when Discord would stop ringing (33 s after the
  ring), 2 s after everyone leaves the ignored call (Discord's ringtone runs on for
  1.1–1.6 s after a hang-up), on joining any call, on a new ring, when Discord
  disconnects, or when the agent stops.
- **Only what it muted is unmuted.** A session you muted yourself stays muted.
- **Crash-safe.** The muted sessions are written to `silenced-sessions.json` first, and
  the next start unmutes them.
- **While muted, Discord's other sounds are silent too**, for up to 33 s.
- If the audio service can't be identified, Ignore mutes every Discord session when
  you're not in a call, and nothing when you are.

## Message toasts

Every message Discord raises a desktop notification for (DMs, group DMs, and server
messages your notification settings let through) shows on the kiosk as a toast beside
the call box. A toast shows Discord's own title and text, plus the first image, GIF or
video in the message. Images and GIFs play. Tenor and Giphy GIFs arrive as MP4s and loop
silently, as they do in Discord. Spoilers stay blurred until tapped.

- **While Discord is focused,** Discord sends no notifications, so the agent also
  subscribes to new messages (`MESSAGE_CREATE`) on the channels it watches. That's the
  call you're in, any ringing call, and the last 20 DMs and groups you've had a call in
  or been messaged from. A chat starts being watched the first time one of its messages
  arrives as a notification (Discord in the background). Messages from anywhere else,
  such as servers, still need Discord in the background. A message that arrives both
  ways shows once.
- **This needs the `messages.read` scope.** A grant made before it was added still works,
  but without it messages show only while Discord is in the background. Rerun
  `PcHubAgent --authorize` to add it. Without the scope, Discord refuses message events
  with `4005 Invalid channel id`.
- **Do Not Disturb** suppresses notifications. Messages in watched chats still come
  through.
- **Group chats are always named.** The title uses Discord's own label for the group,
  taken from its notifications: the name, or the members for an unnamed group. Before
  any notification has arrived, the agent reads the group's name, or for an unnamed
  group lists who wrote its recent messages. A rename resets it.
- **A picture-only message shows just the picture**, without "Uploaded image.png".
  Pictures come scaled to 640 px through Discord's media proxy, because full-size phone
  photos froze the Pi. Uploaded GIFs come from the original file so they animate.
  Custom emoji are drawn from Discord's CDN. Unicode emoji need the
  `fonts-noto-color-emoji` package on the Pi, which `setup-pi.sh` installs.
- **Link previews may be missing.** The notification fires when the message is created.
  Discord sometimes builds a link's preview a moment later, and the RPC has no event for
  that. Attachments and media links on Discord, Tenor, Giphy or Imgur always show.
- **Media only from trusted hosts:** Discord's CDN and media proxy, Tenor, Giphy and
  Imgur. A message can't make the kiosk fetch from anywhere else.
- **The text leaves the PC.** It travels over the TLS link and is held in memory on the
  Pi, which keeps the last five. It is never logged. To stop forwarding, set
  `"Discord": { "ForwardMessageNotifications": false }`.

## PC audio and media

Nothing here needs setting up, except names for the outputs the hub's Audio tile flips
between. Windows names outputs after the hardware ("XV240Y X1 (NVIDIA High Definition
Audio)"), so give the pair short labels in `appsettings.Local.json`:

```json
"Audio": {
  "Outputs": [
    { "Label": "Speakers",   "Match": "XV240Y" },
    { "Label": "Headphones", "Match": "Headphones" }
  ]
}
```

`Match` is any part of Windows' name, ignoring case. To see the names, and what the agent
reads from the PC, run `PcHubAgent.exe --list-outputs` (from source:
`dotnet run --project agent/src/PcHubAgent -- --list-outputs`):

```text
Outputs (volume 100%):
  * XV240Y X1 (NVIDIA High Definition Audio)  "Speakers"
    Headphones (High Definition Audio Device)  "Headphones"
    24G1WG4 (NVIDIA High Definition Audio)  (no label)
```

Rerun the installer after changing the labels. One tap on the hub's Audio tile cycles
through the labelled outputs; with no labels it cycles through all of them. Every
output, labelled or not, is in the hub's Audio view.

How it works, and its limits:

- **Switching the default output** uses Windows' undocumented `IPolicyConfig` interface,
  as SoundSwitch, EarTrumpet and AudioDeviceCmdlets do; Windows has no public API for it.
  It has been stable since Windows 7, but a Windows update could in principle break it.
  The switch sets every role (console, multimedia, communications), so Discord moves too
  when its output is set to "Default".
- **Nothing is polled.** Windows calls back when an output comes or goes, the default
  changes, the volume moves, or a media app changes track or play state. The mixer's app
  list is the exception: the hub asks for it every few seconds, only while the Audio view
  is open.
- **What's playing** is the session Windows' media keys control if it's playing,
  otherwise any that is playing, otherwise the paused current one. Its artwork is shrunk
  to a small JPEG here; the Pi serves it to the kiosk.
- The media API needs the `net8.0-windows10.0.19041.0` target (Windows 10 2004 or later),
  which makes the published exe about 20 MB bigger.

## Power and the second monitor

- **Lock** calls `LockWorkStation`, which works because the agent runs in your session.
- **Restart** and **Shut down** run `shutdown.exe /r|/s /t 0` a moment after answering the
  Pi. There's no `/f`: an app with unsaved work gets Windows' usual "this app is
  preventing shutdown" screen instead of losing it.
- **Display** detaches and restores the second monitor through Windows' display
  configuration API, the one Win+P uses, so Windows really stops driving it. Name it in
  `appsettings.Local.json` (`--list-outputs` prints the names):

  ```json
  "Display": { "SecondMonitor": "24G1WG4" }
  ```

  "Main only" applies the current layout minus that monitor, without saving it to
  Windows' display database. "Both" applies Windows' saved extended layout, so the
  monitor comes back where it was (checked live 2026-12-04: same position, same 60 Hz).
  Windows moves open windows off a detached monitor; restoring usually puts them back.
  A restart while detached brings it back too. The state follows Windows' own
  display-change event, so Win+P or a cable shows on the hub as well.

## Local pipe: GamingAutomation's clips and the clip-naming mute

[GamingAutomation](https://github.com/angelheredia138/gaming-automation) talks to the agent
over a named pipe on the PC, `\\.\pipe\PcHubAgent.Local` (`Local/LocalBridge.cs`). The
pipe is `CurrentUserOnly`: only your Windows user can open it, including GamingAutomation,
which runs elevated as you. It takes a few connections at once, of two kinds, told apart by
the first line:

**The clip session** (first line is JSON; `Local/ClipLink.cs`, `Local/LocalProtocol.cs`).
GamingAutomation keeps it open and reconnects if the agent restarts. It sends
`{"type":"hello","clips":[...]}` with its 20 newest clips (the clip folder and its
`Starred` subfolder), then `{"type":"clip","clip":{...}}` whenever one changes (saving,
listening for a name, talking, transcribing, named, saved, failed) and
`{"type":"removed","id":...}` when one is deleted. The agent keeps the newest 20
(`Local/ClipBoard.cs`), adds a thumbnail to each saved clip (Windows' own video thumbnail,
shrunk to a 256 px JPEG, made once per clip), and publishes the whole list as
`clips.state`. The Pi's `clips.star`, `clips.undoName` and `clips.retryName` go back down
the pipe as `{"type":"command","req":...,"cmd":"star"|"undoName"|"retryName","id":...}`;
GamingAutomation answers `{"type":"result","req":...,"ok":...,"error":...}` within 10 s,
or the hub says it's still working on it. A clip's id is its original file name without
the extension, so it survives renames and stars.

**The mute** (plain text, one command per line). So friends don't hear a clip's name,
GamingAutomation asks the agent to self-mute you in Discord for those few seconds:

| Command | Answer |
| --- | --- |
| `mute` | `muted`, `already-muted`, `not-in-call`, `busy` or `failed <reason>` |
| `unmute` | `ok` or `failed <reason>` |
| `ping` | `pong` |

The mute goes through the same path as the hub's Mute button, so the hub shows it too.
Only what the hold changed is undone: someone already muted stays muted, and if you
unmute by hand meanwhile, nothing is sent at the end. The hold also ends when the
connection that started it closes (a crash included) or after 20 s, so a lost client
can't leave you muted.

## Voice: talking to Bobo

The agent listens on the PC's mic for "Bobo" (`Voice/`). Everything runs on the PC's CPU,
and nothing is recorded or sent anywhere but the Pi:

1. **Wake word.** `MicCapture` reads the mic at 16 kHz. `WakeWordDetector` runs the
   openWakeWord pipeline in ONNX Runtime: mel spectrogram, then embedding, then the
   trained `bobo.onnx`. It scores every 80 ms. Above `Threshold`, the agent plays the
   listen chime at once and tells the Pi (`bobo.voice` "listening"). One "Bobo" scores
   high for several frames, so a new wake needs the score to have dropped below the line
   first; a second command can follow as soon as the first is written down.
2. **The command.** `SpeechEndpoint` waits for you to stop talking: 800 ms of quiet,
   nothing said within 3 s, or 6 s at most. A desk mic hears the chime, so sound while it
   plays (`ChimeEcho`) can't start that 800 ms on its own: you can wait for the chime
   before talking.
3. **Transcribing.** Whisper (`ggml-base.en.bin`, about 1 s on the CPU) transcribes the
   wake, the command, and the 5 s before the wake (never reaching back into the previous
   command). So "clip that, Bobo" works too.
4. **The command text.** `BoboPhrase` cuts the command out from around the name. With no
   command (just the name, or no name at all), the Pi shows "Didn't catch that".
5. **Doing it.** The Pi gets the command text (`bobo.voice` "heard"), works out what it
   means, carries it out, and shows Bobo's answer on the hub.

While GamingAutomation is naming a clip, the agent ignores the wake word, so the
clip's name isn't taken as a command.

**Models**, in `%LOCALAPPDATA%\PcHubAgent\voice` (kept out of git):
- `bobo.onnx`, `melspectrogram.onnx` and `embedding_model.onnx`;
- `ggml-base.en.bin`, which the installer copies from GamingAutomation if it's missing.

Put them there with `install-agent.ps1 -VoiceModels <folder>`. If any is missing, the
agent still runs, with listening off; Settings on the hub says why.

**Settings › Theme › Listen for "Bobo"** on the hub turns listening on or off. The Pi sends
`voice.setEnabled`, and off closes the mic.

**Options** (`Voice` in `appsettings.Local.json`, all optional):

| Option | Default | |
| --- | --- | --- |
| `Microphone` | the default communications mic | part of a mic's name, such as `Fifine` |
| `Threshold` | `0.3` | wake score, 0–1; lower wakes more easily |
| `ModelFolder` | `%LOCALAPPDATA%\PcHubAgent\voice` | |
| `WhisperThreads` | `4` | |
| `ChimeEcho` | `00:00:00.900` | how long the mic hears the chime |
| `Apps` | none | what "Bobo, open …" may start (below) |

"Open" only starts what's listed, by key. `Aliases` are other ways of saying it. Each
entry gives a `Path` (with optional `Arguments`) or a `Url`. "Close …" ends the
entry's `Process` names (comma-separated, no ".exe"), or else the program in `Path`; a
site with neither closes the browser tab in front. "Close this tab" presses Ctrl+W only
when a browser is the window in front:

A Riot game can set `RiotProduct` (e.g. `"valorant"`): after starting the Riot Client,
the agent presses Play through the client's local API (its lockfile in
`%LOCALAPPDATA%\Riot Games\Riot Client\Config`), retrying for up to 90 s, so the game
starts without a click.

```json
{
  "Voice": {
    "Apps": {
      "valorant": {
        "Label": "Valorant",
        "Aliases": ["val"],
        "Path": "C:\\Riot Games\\Riot Client\\RiotClientServices.exe",
        "Arguments": "--launch-product=valorant --launch-patchline=live",
        "Process": "VALORANT-Win64-Shipping, VALORANT"
      },
      "deadlock": { "Label": "Deadlock", "Url": "steam://rungameid/1422450", "Process": "deadlock" },
      "youtube": { "Label": "YouTube", "Url": "https://www.youtube.com" }
    }
  }
}
```

**What Bobo understands.** The Pi does this in `VoiceIntentParser` by keywords, not
grammar: it finds the action word anywhere in the sentence (each action has a list of
ways to say it: "max", "crank", "kill the music"…), then reads the details from the rest.
Its tests list the phrasings:
- pause, play, skip and go back on Spotify. "Play" only ever means music;
- volume: up, down, to a level, max, half, all the way down, and "what's the volume".
  Plain "volume" is always the PC's. Spotify's only when you say "song", "Spotify",
  "music" or "track". Amounts are used as said ("by 20", "to 40"); a bare up or down is
  10;
- mute or unmute the PC ("mute the PC", "mute the sound");
- switch the PC's output ("switch to headphones", "use the speakers"), matched loosely
  against the outputs' labels and names;
- mute, unmute, deafen and undeafen on Discord, and "is Discord OK";
- what's playing, the time, the date;
- "clip that", which saves OBS's replay buffer through GamingAutomation;
- clips today, phone battery, texts from someone or any texts;
- the second monitor on or off, and locking the PC;
- open an allowlisted app.

Shut down, restart and goodnight are understood but never done by voice. Every command,
what it was understood as and the answer are kept on the Pi only, in
`voice-history.jsonl` in its data folder (the newest 500), to find phrasings to add.

**Checking it without the hub** (from `%LOCALAPPDATA%\PcHubAgent\bin`):
- `PcHubAgent.exe --hear-bobo [seconds] [--threshold 0.3] [--mic name] | Out-Host`
  prints wake scores live from the mic, and the CPU used.
- `PcHubAgent.exe --hear-bobo --wav file.wav | Out-Host` scores a 16 kHz mono wav and
  prints what Whisper hears in it and the command Bobo would take.

## Diagnosing

Set `"Discord": { "LogRawEvents": true }` in `appsettings.Local.json` and rerun the
installer to log every RPC event Discord sends. Message text is redacted to its length,
and attachments and embeds to their count and types (`<1 items: gifv>`). It's noisy, so
turn it off afterwards.

To see what Discord reports about one channel, run
`PcHubAgent.exe --channel <channel id>` from `%LOCALAPPDATA%\PcHubAgent\bin`. It prints
`GET_CHANNEL`, redacted the same way.

## Operating

| | |
| --- | --- |
| Logs | `%LOCALAPPDATA%\PcHubAgent\logs\agent-YYYYMMDD.log` (kept 7 days) |
| Grant | `%LOCALAPPDATA%\PcHubAgent\token.dat`, encrypted with DPAPI (this Windows user only) |
| Re-authorize | `%LOCALAPPDATA%\PcHubAgent\bin\PcHubAgent.exe --authorize \| Out-Host`. The running agent picks the new grant up within 10 s |
| Outputs | `%LOCALAPPDATA%\PcHubAgent\bin\PcHubAgent.exe --list-outputs \| Out-Host` |
| Wake word | `%LOCALAPPDATA%\PcHubAgent\bin\PcHubAgent.exe --hear-bobo 60 \| Out-Host` (see Voice) |
| Run from source | `dotnet run --project agent/src/PcHubAgent` (Debug builds keep a console window) |
| Tests | `dotnet test agent` |

The grant lasts 7 days and is refreshed automatically a day before it expires. If Discord
rejects the refresh, the Pi shows `needsAuthorization`: run `--authorize` again.

## Wire contract

JSON over WebSocket, defined in [`Models/AgentProtocol.cs`](src/PcHubAgent/Models/AgentProtocol.cs)
and duplicated in `backend/src/PcHub.Infrastructure/Discord/AgentProtocol.cs`.
**Change both together.**

- **Pi → agent**, commands: `{"id":"c1","cmd":"answer","channelId":"…"}`. The `cmd`
  values are `ping`, `getState`, `answer`, `leave`, `dismissIncoming`, `setSelfMute`,
  `setSelfDeaf`, `setUserVolume` and `setUserMute`. `answer` joins any channel, which is
  also how a call in progress is rejoined. `dismissIncoming` is Ignore.
- **Pi → agent**, the PC's own commands, namespaced: `audio.setVolume` (`volume` 0–100),
  `audio.setMute` (`value`), `audio.setOutput` (`deviceId`), `audio.getSessions` (the
  response carries `sessions`), `audio.setSessionVolume` and `audio.setSessionMute`
  (`sessionId`), `media.playPause`, `media.next`, `media.previous`, `power.lock`,
  `power.restart`, `power.shutdown`, `display.setMode` (`mode`: `both` or `mainOnly`),
  `clips.save` (OBS's replay buffer, for "clip that"), `voice.setEnabled` (`value`), and
  `apps.open` (`mode`: an allowlist key).
- **Agent → Pi**, each message has a `type`:
  - `response`: `{id, ok, error?: {code, message, rpcCode?, discordState?}, snapshot?, sessions?}`
  - `snapshot`: always sent first on every connection. Carries `instanceId` and `seq`.
  - Events, each with a `seq`: `agentStatus`, `voiceSettings`, `connectionState`
    (transitions only), `callState`, `speaking`, `incomingCall`, `incomingCallEnded`,
    `ongoingCalls` and `notification`; and for the PC, `audio.state`, `media.state` and
    `display.state`, `clips.state` and `bobo.state`, each carrying its whole section. The
    snapshot's `pc` holds them.
  - `bobo.voice` (`phase`: `listening`, `thinking`, `heard` with `text`, or `missed`; and
    an `id` shared by one moment) goes straight to the Pi's voice runner, like the music
    levels (`audio.levels`): `seq` 0, never stored.
  - `incomingCall` carries `channelType` and `channelName` once the agent has read the
    channel. It's sent again with them, so a group ring can name the group.
  - `ongoingCalls` is always the full list of calls going on without the user.
  - `notification` is one message. The state keeps the last five, most recent first, and
    the snapshot carries them, so the kiosk can tell new messages from ones it has shown.

The agent can watch several channels at once because Discord's `VOICE_STATE_*` and
`SPEAKING_*` payloads include `channel_id`.

`seq` increases by one per event within an agent process, across Discord, audio and media
alike (`AgentSequence`). The Pi discards anything at or
below the last `seq` it applied, and asks for a fresh snapshot if it sees a gap.
Responses never carry state, so a slow response can't overwrite newer state.
