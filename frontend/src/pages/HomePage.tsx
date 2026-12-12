import { Fragment, useEffect, useState, type ReactNode } from "react";
import { useNavigate } from "react-router-dom";
import { Clapperboard, Monitor, Music, Power } from "lucide-react";
import { usePlayback } from "../hooks/usePlayback";
import { usePlaybackSync } from "../hooks/usePlaybackSync";
import { useVolumeControl } from "../hooks/useVolumeControl";
import { useMasterVolume } from "../hooks/useMasterVolume";
import { usePc } from "../hooks/usePc";
import { currentOutput, displayTile, nextOutput, outputName, powerTile } from "../context/pcReducer";
import { Clock, SmallClock, WeatherNow } from "../components/home/ClockWeather";
import { HubTile } from "../components/home/HubTile";
import { DiscordTile, useDiscordTileShown } from "../components/home/DiscordTile";
import { DualMonitorIcon } from "../components/home/TileIcons";
import { AmbientScreen, type AmbientTrack } from "../components/home/AmbientScreen";
import { CoverBackdrop } from "../components/home/CoverBackdrop";
import { Bobo } from "../components/bobo/Bobo";
import { BoboCaption } from "../components/bobo/BoboCaption";
import { usePcLevels } from "../hooks/usePcLevels";
import { useBoboMood } from "../hooks/useBoboMood";
import { useLongPress } from "../hooks/useLongPress";
import { useIdle } from "../hooks/useIdle";
import { NowPlayingTile } from "../components/home/NowPlayingTile";
import { PcVolumeSlider } from "../components/home/PcVolumeSlider";
import { outputIcon } from "../components/audio/OutputList";
import { AudioSheet } from "../components/audio/AudioSheet";
import { ClipsSheet } from "../components/clips/ClipsSheet";
import { isClipBusy } from "../utils/clips";
import { DiscordLayer } from "../components/discord/DiscordLayer";
import { DiscordHealthDot } from "../components/discord/DiscordHealthDot";
import { PowerSheet } from "../components/power/PowerSheet";
import { GoodnightScreen } from "../components/power/GoodnightScreen";
import { MissedTextsBadge } from "../components/phone/MissedTextsBadge";
import { PhoneBattery } from "../components/phone/PhoneBattery";
import { MissedTextsSheet } from "../components/phone/MissedTextsSheet";
import { ErrorMessage } from "../components/ErrorMessage";
import { useSettings } from "../context/SettingsContext";
import { visibleTileIds } from "../utils/themes";
import type { TileId } from "../models/settings";

/**
 * Column widths. minmax(0, …) lets a tile shrink below its text (which truncates);
 * plain 1fr would grow to fit it and push the row off the screen. The in-call Discord
 * tile is a little wider, for its three buttons.
 */
const DISCORD_TILE_WIDTH = "minmax(0, 1.4fr)";

/**
 * The home screen.
 *
 * The top edge is a status row: Discord (calls, message toasts) in the top-left corner
 * exactly as on the player, the weather in the top-right with the missed-texts badge
 * beside it. The clock sits centred in the
 * open space below it, where a call box can never cover it. What Spotify is playing
 * (only while it has a track) and the tiles sit along the bottom.
 */
export function HomePage() {
  const navigate = useNavigate();
  const {
    currentTrack,
    isPlaying,
    volumePercent,
    error,
    play,
    pause,
    skipNext,
    syncPlaybackState,
    clearError,
  } = usePlayback();
  const pc = usePc();

  // Keep "what's playing" current while home is showing.
  usePlaybackSync();

  // Two volumes, kept apart: the now-playing bar's slider is Spotify's own (the song's),
  // and the upright slider on the right edge is the PC's, shown whenever the PC is there.
  const spotifyVolume = useVolumeControl(volumePercent);
  const masterVolume = useMasterVolume();

  const openPlayer = () => navigate("/media");

  // The album tint follows Spotify's cover.
  const { settings, setTintArt } = useSettings();
  const coverArt = currentTrack?.albumImageUrl ?? null;
  useEffect(() => setTintArt(coverArt), [coverArt, setTintArt]);

  // The Audio tile: a tap opens the audio panel; the corner badge flips the output.
  const [audioOpen, setAudioOpen] = useState(false);
  const output = currentOutput(pc.audio);
  const target = nextOutput(pc.audio);
  const switching = pc.audio?.outputs.find((o) => o.id === pc.switchingTo) ?? null;
  let audioDetail: string;
  if (!pc.isLive) {
    audioDetail = pc.status ?? "Unavailable";
  } else if (switching) {
    audioDetail = `→ ${outputName(switching)}`;
  } else {
    audioDetail = output ? outputName(output) : "No output";
  }
  const AudioIcon = outputIcon(switching ?? output);

  // The Power tile: turns the PC on while it's off; otherwise opens the power panel.
  const [powerOpen, setPowerOpen] = useState(false);
  const [saidGoodnight, setSaidGoodnight] = useState(false);
  const [missedOpen, setMissedOpen] = useState(false);
  // The clock steps aside while Bobo's caption needs its room.
  const [captionNeedsClock, setCaptionNeedsClock] = useState(false);
  const power = powerTile(pc);

  // The Display tile: one tap detaches or restores the second monitor.
  const display = displayTile(pc, pc.displaySwitchingTo);
  const displayTarget = display.target;

  // The Clips tile: opens the recent clips. Lit while GamingAutomation is connected,
  // pulsing while a clip is saving or being named.
  const [clipsOpen, setClipsOpen] = useState(false);
  const clipsConnected = pc.isLive && (pc.clips?.isConnected ?? false);
  const latestClip = pc.clips?.items[0] ?? null;
  const clipsDetail = !pc.isLive
    ? (pc.status ?? "Unavailable")
    : !clipsConnected
      ? "GamingAutomation off"
      : (latestClip?.name ?? (latestClip ? "Latest clip unnamed" : "No clips"));

  // The tiles, in the order and selection chosen in the settings.
  const tiles: Record<TileId, ReactNode> = {
    music: <HubTile icon={Music} label="Music" detail="Spotify" onClick={openPlayer} />,
    discord: <DiscordTile />,
    audio: (
      <HubTile
        icon={AudioIcon}
        label="Audio"
        detail={audioDetail}
        isActive={pc.isLive}
        isBusy={switching !== null}
        onClick={() => setAudioOpen(true)}
        badge={
          pc.isLive && target
            ? {
                icon: outputIcon(target),
                label: `Switch to ${outputName(target)}`,
                onClick: switching ? undefined : () => void pc.switchOutput(target.id),
              }
            : undefined
        }
      />
    ),
    display: (
      <HubTile
        icon={display.isMainOnly ? Monitor : DualMonitorIcon}
        label="Display"
        detail={display.detail}
        isActive={display.isMainOnly}
        isBusy={pc.displaySwitchingTo !== null}
        onClick={displayTarget ? () => void pc.setDisplayMode(displayTarget) : undefined}
      />
    ),
    power: (
      <HubTile
        icon={Power}
        label="Power"
        detail={power.detail}
        isActive={power.kind === "on"}
        isBusy={power.kind === "waking"}
        onClick={power.tapWakes ? () => void pc.wake() : () => setPowerOpen(true)}
        onMore={() => setPowerOpen(true)}
        moreLabel="Open power options"
      />
    ),
    clips: (
      <HubTile
        icon={Clapperboard}
        label="Clips"
        detail={clipsDetail}
        isActive={clipsConnected}
        isBusy={pc.clips?.items.some(isClipBusy) ?? false}
        onClick={() => setClipsOpen(true)}
      />
    ),
  };
  // Ambient mode after a while without a touch: the cover of whatever plays, or a big
  // clock. Waking closes any sheet that was open, so a tap lands on a clean home.
  const { isIdle, wake } = useIdle(settings.ambientMinutes ?? 2);
  // Holding the weather opens settings too: nothing of Bobo's is ever drawn over that corner.
  const weatherPress = useLongPress(() => navigate("/settings"));
  const wakeHome = () => {
    setPowerOpen(false);
    setMissedOpen(false);
    setAudioOpen(false);
    setClipsOpen(false);
    wake();
  };
  // Bobo above the clock (and in ambient), reacting to what happens on the hub.
  const showBobo = settings.bobo !== false;
  const bobo = useBoboMood(isIdle);
  const boboMood = bobo.mood;
  // While music plays: the PC's music levels, for his bop and the equalizer behind him.
  usePcLevels(showBobo && isPlaying);

  // The blurred cover behind home while a song plays, if Settings › Theme asks for it.
  const backdropUrl = settings.coverBackground && isPlaying ? coverArt : null;

  const ambientTrack: AmbientTrack | null =
    currentTrack && isPlaying
      ? { title: currentTrack.title, artist: currentTrack.artist, imageUrl: currentTrack.albumImageUrl }
      : null;

  // Discord's tile is there only during a call.
  const inCall = useDiscordTileShown();
  const shownTiles = visibleTileIds(settings.tiles).filter((id) => id !== "discord" || inCall);
  const columns = shownTiles.map((id) => (id === "discord" ? DISCORD_TILE_WIDTH : "minmax(0, 1fr)")).join(" ");

  return (
    <div className="relative flex h-screen w-full flex-col overflow-hidden hub-bg">
      <CoverBackdrop imageUrl={backdropUrl} />
      <div className="relative z-20 flex h-full flex-col p-6">
        {/* Inside this layer, under the Discord corner and its overlays, so calls and
            toasts still show over ambient mode. */}
        {isIdle && (
          <AmbientScreen
            track={ambientTrack}
            boboMood={showBobo ? boboMood : null}
            boboHearts={bobo.hearts}
            coverBackground={settings.coverBackground === true}
            boboListening={isPlaying}
            onWake={wakeHome}
            onOpenMissed={() => {
              wakeHome();
              setMissedOpen(true);
            }}
          />
        )}

        <DiscordLayer>
          {error && (
            <ErrorMessage
              message={error}
              onRetry={syncPlaybackState}
              onDismiss={clearError}
            />
          )}
          {pc.error && <ErrorMessage message={pc.error} onDismiss={pc.clearError} />}
        </DiscordLayer>

        {/* With Bobo in the middle, the time and date sit small at the top centre; they
            step aside while he talks, so his caption can sit above his headphones. */}
        {showBobo && (
          <div
            className={`absolute left-1/2 top-5 -translate-x-1/2 transition-opacity duration-300 ${
              pc.bobo?.moment && captionNeedsClock ? "pointer-events-none opacity-0" : ""
            }`}
          >
            <SmallClock onLongPress={() => navigate("/settings")} />
          </div>
        )}

        <div className="absolute right-6 top-5 flex items-start gap-4">
          <div className="pt-1.5">
            <MissedTextsBadge onOpen={() => setMissedOpen(true)} />
          </div>
          <div className="flex flex-col items-end gap-1">
            <div className="select-none" {...weatherPress}>
              <WeatherNow compact={showBobo} />
            </div>
            <div className="flex items-center gap-2 pr-2">
              <PhoneBattery />
              <DiscordHealthDot />
            </div>
          </div>
        </div>

        {/* The PC's volume, between the weather corner and the tiles. */}
        {masterVolume.isAvailable && (
          <PcVolumeSlider
            master={masterVolume}
            className={`absolute bottom-[92px] right-6 ${showBobo ? "top-[100px]" : "top-[148px]"}`}
          />
        )}

        {/* Bobo (or, with him off, the big clock), centred in whatever space the bottom row leaves. */}
        <div className={`flex flex-1 items-center justify-center ${showBobo ? "pt-24" : "pt-8"}`}>
          {showBobo ? (
            !isIdle && (
              <div className="relative">
                <Bobo mood={boboMood} size={250} onTap={bobo.poke} listening={isPlaying} hearts={bobo.hearts} />
                {/* What he says, over his headphones. */}
                <BoboCaption
                  moment={pc.bobo?.moment ?? null}
                  onOpenTexts={() => setMissedOpen(true)}
                  withPhones={isPlaying}
                  onNeedsClockRoom={setCaptionNeedsClock}
                />
              </div>
            )
          ) : (
            <Clock onLongPress={() => navigate("/settings")} />
          )}
        </div>

        {currentTrack && (
          <div className={`mb-2 ${masterVolume.isAvailable ? "mr-16" : ""}`}>
            <NowPlayingTile
              title={currentTrack.title}
              artist={currentTrack.artist}
              imageUrl={currentTrack.albumImageUrl}
              isPlaying={isPlaying}
              onOpen={openPlayer}
              onPlayPause={isPlaying ? pause : play}
              onSkipNext={skipNext}
              showVolume={volumePercent !== null}
              {...spotifyVolume}
            />
          </div>
        )}

        <div className="grid gap-3" style={{ gridTemplateColumns: columns }}>
          {shownTiles.map((id) => (
            <Fragment key={id}>{tiles[id]}</Fragment>
          ))}
        </div>
      </div>

      {audioOpen && !isIdle && <AudioSheet onClose={() => setAudioOpen(false)} />}
      {clipsOpen && !isIdle && <ClipsSheet onClose={() => setClipsOpen(false)} />}
      {powerOpen && !isIdle && <PowerSheet onClose={() => setPowerOpen(false)} onGoodnight={() => setSaidGoodnight(true)} />}
      {missedOpen && !isIdle && <MissedTextsSheet onClose={() => setMissedOpen(false)} />}
      {saidGoodnight && <GoodnightScreen />}
    </div>
  );
}
