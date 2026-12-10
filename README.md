# PC Hub

A small touchscreen hub for a Windows PC, running on a Raspberry Pi 4 with an 800×480
display. It started life as a Spotify remote and grew into a control panel for the PC
next to it: what's playing, audio outputs, Discord calls, the second monitor, power, and
iPhone text popups.

Built with React (TypeScript) and an ASP.NET Core 8 backend on the Pi, plus a small
Windows agent on the PC.

## Features

- **Home screen:** a big clock and the current weather, a now-playing bar with touch
  volume, and a row of icon tiles. Long-press the clock for **Settings**. After a while
  without a touch it turns **ambient**: the cover of what Spotify plays, or a big clock.
- **Music:** a full Spotify player (`/media`): playback controls, seek, shuffle,
  playlists, devices, an animated album-art background.
- **Audio:** the tile's corner badge flips the PC between speakers and headphones; a tap
  opens a panel with master volume, every output, and a per-app mixer.
- **Display:** one tap detaches or restores the second monitor.
- **Power:** wake the PC with Wake-on-LAN; lock, restart, shut down, or **Goodnight**
  (PC off, then the hub).
- **Discord calls:** a full-screen incoming-call screen with Answer and Decline; during
  a call, a tile with mute, deafen and leave, a call box with everyone's avatars and
  speaking rings, and a call sheet with per-person volume. Message toasts with GIFs.
- **iPhone texts and calls:** popups over Bluetooth (Apple Notification Center Service),
  with contact photos, and a missed badge that clears as you read on the phone. Group
  chats show which group a text went to, and the missed list keeps each group's texts
  together, naming who sent each. When the
  phone rings (Phone, FaceTime, WhatsApp, any app using iOS's call screen), a full-screen
  ring with Decline and Answer (the call itself stays on the phone); missed calls join
  the badge.
- **Settings:** eight colour themes (and an optional tint from the playing album art),
  the ambient-mode delay, which tiles show and in what order, contact photos added from
  your phone by scanning a QR code (crop to a circle, rename, replace), and pairing a new
  phone. Settings live on the Pi, so they survive a kiosk reset.
- **Built for a finger:** swipe to scroll everywhere, no text selection, no pinch-zoom
  or swipe-back, and big touch targets (the player's playlist picker is a scrollable
  sheet of covers).

## How it fits together

```
 iPhone ──Bluetooth (ANCS)──▶ ┌──────────── Raspberry Pi ────────────┐
                              │ ancs4linux → phone-bridge.py          │
                              │ PcHub.Api (ASP.NET Core, port 5000)   │◀── Spotify Web API
                              │   serves the React app to Chromium    │◀── Open-Meteo (weather)
                              │   in kiosk mode on the touchscreen    │
                              └───────────────▲───────────────────────┘
                                              │ WebSocket over pinned TLS (:5001)
                              ┌───────────────┴───────────────────────┐
                              │ PcHubAgent (Windows, Scheduled Task)  │
                              │   Discord RPC, Core Audio, media      │
                              │   sessions, displays, power           │
                              └──────────────── PC ───────────────────┘
```

## Repository layout

```
pc-hub/
├── backend/                  ASP.NET Core 8, Clean Architecture
│   ├── PcHub.sln
│   ├── src/PcHub.Api/            controllers, WebSocket endpoints, Program.cs
│   ├── src/PcHub.Core/           interfaces, models, options, exceptions
│   ├── src/PcHub.Infrastructure/ Spotify, weather, sessions, agent link, phone, settings
│   └── tests/PcHub.Tests/        xUnit
├── agent/                    the Windows agent (see agent/README.md)
│   ├── PcHubAgent.sln
│   ├── src/PcHubAgent/
│   ├── tests/PcHubAgent.Tests/
│   └── install/install-agent.ps1
├── frontend/                 React 19, TypeScript, Vite, Tailwind CSS 4
├── deploy/                   Pi build and setup scripts, systemd unit, kiosk entry
├── docs/                     audit and Discord feasibility notes
└── prompts/                  the development handoffs; 13-pc-hub-roadmap.md is the map
```

## Tech stack

| Layer | Technologies |
| --- | --- |
| Frontend | React 19, TypeScript 5.9, Vite 7, Tailwind CSS 4, React Router 7, Lucide |
| Backend | ASP.NET Core 8 Web API, C#, Clean Architecture (Api · Core · Infrastructure) |
| Agent | .NET 8 for Windows: Discord RPC over IPC, Core Audio, Windows media sessions, display configuration |
| Phone | ancs4linux (BlueZ) and a small Python bridge |
| Tests | xUnit (backend and agent), Vitest (frontend) |

## Local development

Prerequisites: the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0),
[Node.js](https://nodejs.org/) 20+, and a
[Spotify Developer](https://developer.spotify.com/dashboard) application.

1. Put your Spotify credentials in `backend/src/PcHub.Api/appsettings.Development.json`
   (gitignored):

   ```json
   {
     "Spotify": {
       "ClientId": "YOUR_SPOTIFY_CLIENT_ID",
       "ClientSecret": "YOUR_SPOTIFY_CLIENT_SECRET",
       "RedirectUri": "http://127.0.0.1:5173/callback"
     }
   }
   ```

   Register `http://127.0.0.1:5173/callback` as a Redirect URI in the Spotify dashboard
   (Spotify doesn't accept `localhost`; use the loopback IP).

2. `cp frontend/.env.example frontend/.env` (it points the dev server at
   `http://127.0.0.1:5000`).

3. Run the backend: `cd backend/src/PcHub.Api && dotnet run`.

4. Run the frontend: `cd frontend && npm install && npm run dev`, then open
   `http://127.0.0.1:5173` and log in with Spotify.

### Tests

```bash
cd backend && dotnet test     # sessions, Spotify parsing, agent link, phone, settings
cd agent && dotnet test       # Discord IPC, call tracking, PC state, reconnects
cd frontend && npm test       # reducers and pure helpers
```

## Deploying to the Pi

Requirements: a Raspberry Pi 4/5 on **64-bit** Raspberry Pi OS with the desktop
(Chromium), SSH enabled.

```bash
# On the dev machine: builds the frontend into a self-contained linux-arm64 backend
bash deploy/build-for-pi.sh

# First install: copy and run the setup script on the Pi
scp -r publish/* <user>@raspberrypi.local:~/pc-hub/
ssh <user>@raspberrypi.local 'cd ~/pc-hub && sudo bash setup-pi.sh'
```

`setup-pi.sh` installs the `pc-hub` systemd service and, optionally, the Chromium kiosk
autostart (`pc-hub-kiosk.desktop`). With the kiosk it also turns off labwc's
touch-to-mouse emulation, so Chromium gets real touch and swipes scroll (this needs the
reboot below). Then create `~/pc-hub/appsettings.Production.json`
on the Pi (gitignored) with your Spotify credentials and
`"RedirectUri": "http://127.0.0.1:5000/callback"`, register that same URI in the Spotify
dashboard, and reboot.

**Updating:** one command from the dev PC (Git Bash):

```bash
bash deploy/deploy.sh              # everything: builds, restarts the service, reloads the kiosk
bash deploy/deploy.sh --frontend   # just the web app, in about 10 seconds
```

It uses `PI_HOST` (default `angel@raspberrypi.local`) and `PI_KEY` (default
`~/.ssh/id_ed25519_pi` when present), and never touches the Pi's settings file, `data/`,
`contacts/` or the systemd drop-in.

What lives only on the Pi (never in the repo, which is public):

| File | What |
| --- | --- |
| `appsettings.Production.json` | Spotify credentials, `Weather` (the location), `Phone`, `Pc` (the PC's MAC for Wake-on-LAN) |
| `/etc/systemd/system/pc-hub.service.d/discord.conf` | The agent token and the TLS endpoint for the agent (written by `setup-discord.sh`, root-only) |
| `data/` | The encrypted Spotify session, its key ring, the agent TLS certificate, and `settings.json` (theme, tiles) |
| `contacts/` | Contact photos and `contacts.json` |

### Optional pieces

- **PC agent** (Discord, audio, media, display, power): on the Pi,
  `echo "<agent token>" | sudo bash ~/pc-hub/setup-discord.sh`; on the PC, fill in
  `agent/src/PcHubAgent/appsettings.Local.json` and run
  `agent\install\install-agent.ps1`. Full steps in [`agent/README.md`](agent/README.md).
- **iPhone texts:** `sudo bash ~/pc-hub/setup-phone.sh` on the Pi, set `Phone:Enabled`
  to true, reboot, then **Settings › Phone › Pair a new phone** on the hub.
- **Weather:** set `Weather:Latitude` and `Weather:Longitude` in the Pi's settings file.
- **Wake-on-LAN:** set `Pc:MacAddress`, and enable Wake on Magic Packet on the PC's
  network card and in its BIOS.

## Logging in

The hub's session comes from a Spotify login, kept encrypted on disk, so restarts and
reboots come back logged in. Two constraints shape it:

- **Log in on the Pi itself.** The redirect URI is a single fixed origin,
  `http://127.0.0.1:5000/callback`, and the `oauth_state` cookie is set on whichever host
  the browser used. Spotify requires HTTPS for any non-loopback redirect URI, so
  `http://<pi-ip>:5000/callback` can't be registered at all.
- A session is destroyed only when Spotify rejects the refresh token (`invalid_grant`).
  Network errors, timeouts and Spotify 5xx return `503` and leave it alone.

To force a fresh login: `sudo systemctl stop pc-hub && rm ~/pc-hub/data/session.dat && sudo systemctl start pc-hub`.

## Troubleshooting

- **"Invalid OAuth state."** You browsed from a different origin than the redirect URI;
  log in from the kiosk at `http://127.0.0.1:5000`.
- **"No active Spotify device."** The PC's Spotify client has idled out; play something
  on it once. This never logs you out.
- **The kiosk shows a connection-refused page after boot.** The kiosk entry waits up to
  60 s for `/api/health`; if it still fails, check
  `sudo journalctl -u pc-hub -n 50`.
- **Dragging selects text or won't scroll.** The touchscreen is being sent as a mouse:
  set `mouseEmulation="no"` on the `<touch>` line in `~/.config/labwc/rc.xml` and reboot
  (`setup-pi.sh` does this).
- **Discord tile says the agent is off.** Check the `PcHubAgent` Scheduled Task on the PC
  and its logs in `%LOCALAPPDATA%\PcHubAgent\logs`.
- **Texts stopped arriving.** If the phone shows as connected, the ANCS observer may have
  missed it reconnecting; `ancs-watchdog` (installed by `setup-phone.sh`) notices within
  about two minutes and restarts the observer, or do it now with
  `sudo systemctl restart ancs4linux-observer` (`journalctl -u ancs-watchdog` shows what
  it did). Otherwise reboot the Pi rather than restarting Bluetooth; see
  `prompts/13-pc-hub-roadmap.md` §5 for the hard-won Bluetooth notes.

## Project Reflections
I've been at my current position for a little less than a year now, and I really wanted to employ the clean architecture and best practices I utilize there in a personal project. I knew Spotify's API was changing, so I figured revisiting an old project of mine would be apt. I also wanted to freshen up my React skills, and also start utilizing GitHub Copilot Agents more, as well as prompt engineering, and overall utilization of AI as a pair programmer. In addition, I wanted to use the SDLC outside of a professional work setting. I just wanted to keep up some good habits, while building fixing something old, and bringing in some new flair about it. I'm trying to be more open about my AI usage, as it's getting more and more normalized. At my job, they just started rolling out Copilot licenses, and demoed this sort of prompt engineering style, so I figured who cares, everyone's doing it. If you got this far in the README, thanks! 
