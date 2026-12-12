# Everything Bobo understands

Say **"Bobo"** first, then the command, or the command then "Bobo" ("clip that, Bobo").
Wording is loose: Bobo looks for the **key words** anywhere in the sentence, so "can you
please turn the music up a bit" works the same as "music up". Under each answer on the
hub, in quotes, is **what he heard you say**: if that's wrong, the mishearing is the
problem, not the command.

Each section gives the key words, then example sentences to test. Plain "volume" always
means the **PC's** volume. It means **Spotify's** only when you say *song*, *music*,
*Spotify* or *track*.

The source of truth is `backend/src/PcHub.Infrastructure/Voice/VoiceIntentParser.cs`
and its tests in `backend/tests/PcHub.Tests/BoboVoiceTests.cs`.

## Never mind

| What | Key words | Try |
| --- | --- | --- |
| Cancel (nothing happens, the caption clears) | never mind, cancel, forget it, nothing, no | "never mind" |
| Do not disturb (stops listening; turn it back on in Settings › Theme › Listen for "Bobo") | do not disturb, don't disturb, stop listening, turn off listening, leave me alone | "do not disturb" |
| Bare "stop" | stop, stop it, okay stop | music playing: pauses it; nothing playing: cancels |

## Music (Spotify)

| Does | Key words | Try saying |
| --- | --- | --- |
| Play / resume | play, resume, unpause, continue, keep playing, hit play, start the music, put some music on, turn on the music, music on, unmute the music | "play", "resume the music", "put some music on", "play something" |
| Pause | pause, stop the music / the song, kill the music / kill it, turn the music off, turn it off, turn off the music, hold the music, shush, mute the music | "pause", "stop", "kill the music", "turn the music off" |
| Next song | skip, next, another song, different song, change the song, new song, switch songs | "skip", "next song", "I don't like this, skip it", "play a different song" |
| Previous song | previous, go back, back, last song, back a song, rewind, replay, play that again, restart the song, one back | "go back", "previous song", "play that again", "restart the song" |
| What's playing | what's playing, what song, which song, what's this song, who sings this, who's this, what am I listening to, now playing | "what's playing?", "what song is this?", "who sings this?" |

"Play" only ever means music: "play something by Drake" just resumes Spotify (he can't
search). If Spotify has gone to sleep, "play" wakes it on the PC.

## Volume

**Spotify's** when you say *song / music / Spotify / track*, otherwise the **PC's**.

| Does | Key words | Try saying |
| --- | --- | --- |
| Up 10 | louder, raise, increase, higher, crank, boost, pump, bump, turn it up, music up, up the volume | "turn it up", "louder", "crank the music", "music up", "pump up the music" |
| Down 10 | quieter, softer, lower, decrease, reduce, drop, turn it down, music down, bring it down | "turn it down", "quieter", "lower the music", "song down", "bring it down a bit" |
| Up/down by an amount | … by N | "raise the volume by 20", "lower the song volume by fifteen" |
| To a level | to N, at N, "volume N" | "volume to 40", "set the music to 60 percent", "volume 30" |
| Max | max, maximum, full, full blast, blast, all the way up | "max the song volume", "crank it all the way up", "blast the music" |
| Zero | all the way down | "turn it all the way down" |
| Half | half (with a song word: the song) | "half volume", "half Spotify", "music at half" |
| Ask | what's the volume, how loud, what volume | "what's the volume?", "what's the song volume?" |

Numbers work as digits or words ("forty five", "a hundred").

## PC sound

| Does | Key words | Try saying |
| --- | --- | --- |
| Mute the PC | mute + pc / computer / sound / speakers / audio / everything / volume | "mute the PC", "mute the sound" |
| Unmute the PC | unmute + the same words | "unmute the PC", "unmute everything" |
| Switch output | switch, swap, output, change the audio/sound, use the …, play it on the …, put the sound on … | "switch to headphones", "switch to speakers", "use my headset", "play it on the speakers", "headphones" |

Output names are matched loosely against the labels on the hub's Audio page and the
Windows names: *headphones / headset / earbuds / earphones / buds* all mean the headset,
*speakers / speaker* the speakers, and *monitor / screen / tv / display* an output on a
monitor. You can also say a label or part of a Windows name ("switch to Arctis").
Already on it: he says so.

## Discord

| Does | Key words | Try saying |
| --- | --- | --- |
| Mute yourself | mute (alone, or with me / my mic / Discord) | "mute", "mute me", "mute my mic", "mute me on Discord" |
| Unmute yourself | unmute | "unmute", "unmute my mic" |
| Deafen | deafen | "deafen", "deafen me" |
| Undeafen | undeafen | "undeafen" |
| How's Discord | discord, in a call, the call | "is Discord OK?", "how's Discord?", "who's in the call?" |

"How's Discord" answers with: not running / connecting / needs approving, or "Discord's
fine", or the call you're in, how many others, and whether you're muted or deafened.

## Clips (OBS through GamingAutomation)

| Does | Key words | Try saying |
| --- | --- | --- |
| Save a clip now | clip that / it / this, clip, save that, save the clip, save the replay, record that | "clip that", "Bobo, clip it", "clip that, Bobo", "save the replay" |
| Clips today | clips, how many clips | "how many clips today?", "how many clips did I save?" |

## Phone

| Does | Key words | Try saying |
| --- | --- | --- |
| Battery | battery, charge, charged | "what's my phone battery?", "is my phone charged?" |
| Texts | text(s), texted, message(s), messaged | "any new texts?", "read my texts", "texts from Mom", "did Mom text me?" |

For "texts from …", the newest one shows over Bobo; tap it for the full list.

## Time and date

| Does | Key words | Try saying |
| --- | --- | --- |
| Time | what time, the time, time | "what time is it?", "what's the time?" |
| Date | what day, the date, today's date, what date | "what's the date?", "what day is it?" |

## Monitors and the PC

| Does | Key words | Try saying |
| --- | --- | --- |
| Second monitor off | second/other monitor/screen + off / disable / only / one / main / just | "turn off the second monitor", "just the main screen", "one monitor" |
| Second monitor on | second/other monitor/screen (+ on), both monitors, extend the displays | "turn the second screen on", "both monitors" |
| Lock the PC | lock | "lock the PC", "lock my computer" |
| Shut down, restart, goodnight | shut down, restart, reboot, goodnight, turn off the PC, power off | **Refused on purpose**: "Not by voice: use the Power page" |

## Apps

| Does | Key words | Try saying |
| --- | --- | --- |
| Open an app or site | open, launch, run, start, go to, pull up, bring up, load, fire up, boot up | "open YouTube", "fire up Valorant" |

Only apps listed under `Voice:Apps` in the agent's `appsettings.Local.json` open; anything
else gets "I can't open …". With no list, nothing opens. See `agent/README.md`.

## What the answers mean

| On the hub | Meaning |
| --- | --- |
| "Listening…" | He heard his name; say the command. |
| The command in quotes, pulsing | He's writing it down. |
| His answer in white, with what he heard in quotes under it | Done. |
| Amber "Didn't catch that" + what he heard | He woke but got no command out of it. |
| "I didn't quite catch that" + what he heard | He heard it, but no key word matched. Tell Claude the quoted words to add them. |
| Other amber answers | The command was understood but failed (Spotify asleep, no second monitor…). |

Everything said is also kept on the Pi in `~/pc-hub/data/voice-history.jsonl`: what was
heard, what it was understood as, and the answer. That's the list to grow the phrasings
from.

## A quick test run

1. "Bobo, pause", then straight away "Bobo, play".
2. "Bobo" on its own (expect "Didn't catch that").
3. "Bobo, max the song volume", "Bobo, crank the music", "Bobo, turn it down".
4. "Bobo, switch to headphones", then "Bobo, switch to speakers".
5. "Bobo, what's playing?", "Bobo, what time is it?", "Bobo, what's the date?".
6. "Bobo, is Discord OK?", "Bobo, what's my phone battery?", "Bobo, any new texts?".
7. "Bobo, how many clips today?"; in a game, "clip that, Bobo".
8. "Bobo, mute the PC", then "Bobo, unmute the PC".
9. Something he doesn't know: "Bobo, what's the weather?".

## Are you sure?

Lock, restart, shut down and goodnight ask first ("Shut down the PC?"). After the chime,
answer **without** saying "Bobo": yes, yeah, yep, sure, do it, go ahead, okay; or no,
nope, nah, wait, cancel. Anything else, or nothing within 12 s, does nothing. If the PC
can't listen for the answer, "Bobo, yes" also works within those 12 s.

## Hub pages

| What | Key words | Try |
| --- | --- | --- |
| Home | go home, home, take me back to the home screen | "go home" |
| Settings | go to settings, open settings, show me the settings | "go to settings" |
| Music page | go to music, go to Spotify, go to the player | "go to Spotify" (but "open Spotify" opens the app) |

## Closing

| What | Key words | Try |
| --- | --- | --- |
| Close an app or game on the list (asked nicely, ended after 5 s if it's still open) | close, quit, exit, close out of; "all … tabs" closes the whole browser | "close Firefox", "quit Valorant", "close all Firefox tabs" |
| Close the browser tab in front (Ctrl+W, only when a browser is in front) | close this tab, close the tab | "close this tab" |
| Close a site on the list | close + the site | "close YouTube" closes the tab in front |

## Spotify: playing something

"Play" or "shuffle" plus a name. Your own playlists are checked first, then Spotify's
search; Bobo says what he picked. Names may be misspelled a little ("late nite").

| What | Key words | Try |
| --- | --- | --- |
| Anything (your playlist if it's a close match, else the best artist, album or song) | play X, shuffle X | "play Kendrick", "shuffle Frank Ocean" |
| One of your playlists | play my X, play my X playlist, play the playlist X | "play my gym playlist" |
| An artist | play something by X, play the artist X | "play something by Drake" |
| An album (in order; "shuffle" shuffles it) | play the album X (by Y), play X album | "shuffle the album Blonde" |
| A song | play the song X, play X by Y | "play Nights by Frank Ocean" |
| Shuffle | shuffle on/off, stop shuffling | "shuffle off" |
| Repeat | repeat this song, loop the playlist, repeat off | "repeat this song" |
| Which playlist | what playlist is this, what album is this | "what playlist is this" |

"Play", "play the music" and "play something" still just resume.
