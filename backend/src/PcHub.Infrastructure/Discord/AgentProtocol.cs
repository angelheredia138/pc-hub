using System.Text.Json;

namespace PcHub.Infrastructure.Discord;

// The wire contract between this agent and the Pi.
//
// These records are deliberately duplicated from the agent's
// agent/src/PcHubAgent/Models/AgentProtocol.cs rather than shared through a
// package: the two run on different machines with different deploy cycles, and the
// contract is small. Change both together.
//
// Every agent → Pi message carries a "type". Every state event carries "seq", which
// increases monotonically per agent instance; the Pi ignores any event at or below the
// last seq it applied, so a late frame can never overwrite fresher state (audit P1-8).

/// <summary>
/// The JSON options used on the agent ⇄ Pi link.
/// </summary>
public static class AgentProtocol
{
    /// <summary>
    /// camelCase JSON, matching the Pi's ASP.NET Core defaults.
    /// </summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Message type for <see cref="SnapshotMessage"/>.</summary>
    public const string SnapshotType = "snapshot";

    /// <summary>Message type for <see cref="ResponseMessage"/>.</summary>
    public const string ResponseType = "response";

    /// <summary>Message type for <see cref="AgentStatusEvent"/>.</summary>
    public const string AgentStatusType = "agentStatus";

    /// <summary>Message type for <see cref="VoiceSettingsEvent"/>.</summary>
    public const string VoiceSettingsType = "voiceSettings";

    /// <summary>Message type for <see cref="ConnectionStateEvent"/>.</summary>
    public const string ConnectionStateType = "connectionState";

    /// <summary>Message type for <see cref="CallStateEvent"/>.</summary>
    public const string CallStateType = "callState";

    /// <summary>Message type for <see cref="SpeakingEvent"/>.</summary>
    public const string SpeakingType = "speaking";

    /// <summary>Message type for <see cref="IncomingCallEvent"/>.</summary>
    public const string IncomingCallType = "incomingCall";

    /// <summary>Message type for <see cref="IncomingCallEndedEvent"/>.</summary>
    public const string IncomingCallEndedType = "incomingCallEnded";

    /// <summary>Message type for <see cref="OngoingCallsEvent"/>.</summary>
    public const string OngoingCallsType = "ongoingCalls";

    /// <summary>Message type for <see cref="NotificationEvent"/>.</summary>
    public const string NotificationType = "notification";

    /// <summary>Message type for <see cref="AudioStateEvent"/>.</summary>
    public const string AudioStateType = "audio.state";

    /// <summary>Message type for <see cref="MediaStateEvent"/>.</summary>
    public const string MediaStateType = "media.state";

    /// <summary>Message type for <see cref="DisplayStateEvent"/>.</summary>
    public const string DisplayStateType = "display.state";

    /// <summary>Message type for <see cref="ClipsStateEvent"/>.</summary>
    public const string ClipsStateType = "clips.state";

    /// <summary>Message type for <see cref="AudioLevelsEvent"/>.</summary>
    public const string AudioLevelsType = "audio.levels";

    /// <summary>Message type for <see cref="BoboStateEvent"/>.</summary>
    public const string BoboStateType = "bobo.state";

    /// <summary>Message type for <see cref="BoboVoiceEvent"/>.</summary>
    public const string BoboVoiceType = "bobo.voice";

    /// <summary>How many recent clips the state keeps, newest first.</summary>
    public const int MaxClips = 20;

    /// <summary>How many recent message notifications the state keeps, most recent first.</summary>
    public const int MaxNotifications = 5;
}

/// <summary>
/// The agent's view of the Discord client.
/// </summary>
public static class DiscordClientStates
{
    /// <summary>The agent has not yet determined Discord's state.</summary>
    public const string Unknown = "unknown";

    /// <summary>No Discord pipe exists — Discord is closed.</summary>
    public const string NotRunning = "notRunning";

    /// <summary>Connecting or authenticating.</summary>
    public const string Connecting = "connecting";

    /// <summary>No usable grant; run <c>--authorize</c> on the PC.</summary>
    public const string NeedsAuthorization = "needsAuthorization";

    /// <summary>Discord refused the RPC scopes.</summary>
    public const string ScopeRevoked = "scopeRevoked";

    /// <summary>Connected, authenticated and subscribed.</summary>
    public const string Ready = "ready";
}

/// <summary>
/// Why an incoming call stopped being incoming.
/// </summary>
public static class IncomingCallEndReasons
{
    /// <summary>The call was joined.</summary>
    public const string Answered = "answered";

    /// <summary>The caller left before it was answered.</summary>
    public const string CallerLeft = "callerLeft";

    /// <summary>No resolution arrived before the timeout.</summary>
    public const string Timeout = "timeout";

    /// <summary>Dismissed from the Pi ("Decline").</summary>
    public const string Dismissed = "dismissed";

    /// <summary>The connection to Discord was lost.</summary>
    public const string Lost = "lost";
}

/// <summary>
/// Stable error codes on <see cref="AgentError"/>.
/// </summary>
public static class AgentErrorCodes
{
    /// <summary>Discord is not connected and ready. <see cref="AgentError.DiscordState"/> says why.</summary>
    public const string DiscordUnavailable = "DISCORD_UNAVAILABLE";

    /// <summary>Discord answered with an RPC error. <see cref="AgentError.RpcCode"/> has the code.</summary>
    public const string RpcError = "RPC_ERROR";

    /// <summary>The target user is not in the current call (RPC 4010).</summary>
    public const string InvalidUser = "INVALID_USER";

    /// <summary>Another RPC application holds the voice-settings lock.</summary>
    public const string VoiceSettingsLocked = "VOICE_SETTINGS_LOCKED";

    /// <summary>Bobo can't speak: Piper or its voice is missing, or speech is off.</summary>
    public const string SpeechUnavailable = "SPEECH_UNAVAILABLE";

    /// <summary>The command was malformed.</summary>
    public const string BadRequest = "BAD_REQUEST";

    /// <summary>Discord did not answer in time.</summary>
    public const string Timeout = "TIMEOUT";

    /// <summary>Anything else.</summary>
    public const string Internal = "INTERNAL";

    /// <summary>The PC's audio could not be read or changed (no output device, or Windows refused).</summary>
    public const string AudioUnavailable = "AUDIO_UNAVAILABLE";

    /// <summary>Nothing is playing that the PC's media controls can reach.</summary>
    public const string MediaUnavailable = "MEDIA_UNAVAILABLE";

    /// <summary>The named output device or app session no longer exists.</summary>
    public const string NotFound = "NOT_FOUND";

    /// <summary>The second monitor isn't configured or connected, or Windows refused the change.</summary>
    public const string DisplayUnavailable = "DISPLAY_UNAVAILABLE";

    /// <summary>GamingAutomation isn't connected, or it refused a clip command (the message says why).</summary>
    public const string ClipsUnavailable = "CLIPS_UNAVAILABLE";
}

/// <summary>
/// A command from the Pi. Flat, so it deserializes without polymorphism; only the fields
/// relevant to <see cref="Cmd"/> are set.
/// </summary>
/// <param name="Id">Correlation ID, echoed on the response.</param>
/// <param name="Cmd">The command name.</param>
/// <param name="ChannelId">For <c>answer</c> and <c>dismissIncoming</c>.</param>
/// <param name="UserId">For <c>setUserVolume</c> and <c>setUserMute</c>.</param>
/// <param name="Value">For the boolean setters.</param>
/// <param name="Volume">For <c>setUserVolume</c>, 0–200; for the <c>audio.*</c> volume setters, 0–100.</param>
/// <param name="DeviceId">For <c>audio.setOutput</c>: an <see cref="AudioOutputDto.Id"/>.</param>
/// <param name="SessionId">For the <c>audio.setSession*</c> commands: an <see cref="AudioSessionDto.Id"/>.</param>
/// <param name="Mode">For <c>display.setMode</c>: one of <see cref="DisplayModes"/>; for <c>sound.play</c>, one of <see cref="SoundNames"/>.</param>
/// <param name="ClipId">For the <c>clips.*</c> commands: a <see cref="ClipDto.Id"/>.</param>
/// <param name="Text">For <c>voice.say</c>: what Bobo says.</param>
public sealed record AgentCommand(
    string Id,
    string Cmd,
    string? ChannelId = null,
    string? UserId = null,
    bool? Value = null,
    int? Volume = null,
    string? DeviceId = null,
    string? SessionId = null,
    string? Mode = null,
    string? ClipId = null,
    string? Text = null);

/// <summary>
/// The command names on <see cref="AgentCommand.Cmd"/>.
/// </summary>
public static class AgentCommandNames
{
    /// <summary>Liveness check, sent periodically by the Pi.</summary>
    public const string Ping = "ping";

    /// <summary>Returns a full snapshot.</summary>
    public const string GetState = "getState";

    /// <summary>Joins the call on <see cref="AgentCommand.ChannelId"/>.</summary>
    public const string Answer = "answer";

    /// <summary>Leaves the current call.</summary>
    public const string Leave = "leave";

    /// <summary>Clears the incoming-call state without joining.</summary>
    public const string DismissIncoming = "dismissIncoming";

    /// <summary>Self mute.</summary>
    public const string SetSelfMute = "setSelfMute";

    /// <summary>Self deafen.</summary>
    public const string SetSelfDeaf = "setSelfDeaf";

    /// <summary>Per-user local volume.</summary>
    public const string SetUserVolume = "setUserVolume";

    /// <summary>Per-user local mute.</summary>
    public const string SetUserMute = "setUserMute";

    /// <summary>The PC's master volume, 0–100, on the default output.</summary>
    public const string AudioSetVolume = "audio.setVolume";

    /// <summary>Mutes or unmutes the default output.</summary>
    public const string AudioSetMute = "audio.setMute";

    /// <summary>Makes <see cref="AgentCommand.DeviceId"/> the default output, for every role.</summary>
    public const string AudioSetOutput = "audio.setOutput";

    /// <summary>Lists the apps playing on the default output; the response carries them.</summary>
    public const string AudioGetSessions = "audio.getSessions";

    /// <summary>One app's volume, 0–100.</summary>
    public const string AudioSetSessionVolume = "audio.setSessionVolume";

    /// <summary>Mutes or unmutes one app.</summary>
    public const string AudioSetSessionMute = "audio.setSessionMute";

    /// <summary>Toggles play and pause on the media session the state shows.</summary>
    public const string MediaPlayPause = "media.playPause";

    /// <summary>Skips to the next track on the media session the state shows.</summary>
    public const string MediaNext = "media.next";

    /// <summary>Goes back on the media session the state shows.</summary>
    public const string MediaPrevious = "media.previous";

    /// <summary>Locks the PC.</summary>
    public const string PowerLock = "power.lock";

    /// <summary>Restarts the PC. Answered before Windows begins.</summary>
    public const string PowerRestart = "power.restart";

    /// <summary>Shuts the PC down. Answered before Windows begins.</summary>
    public const string PowerShutdown = "power.shutdown";

    /// <summary>Shows both monitors, or the main one only: <see cref="AgentCommand.Mode"/>.</summary>
    public const string DisplaySetMode = "display.setMode";

    /// <summary>
    /// The hub's screen is showing Bobo grooving: while Spotify plays on the PC, send how
    /// loud it is (<see cref="AudioLevelsEvent"/>), for his bop and the equalizer behind
    /// him. The Pi repeats it every 30 s while the screen watches; the agent stops two
    /// minutes after the last one.
    /// </summary>
    public const string LevelsWatch = "levels.watch";

    /// <summary>Plays a phone sound on the PC: <see cref="AgentCommand.Mode"/> is one of <see cref="SoundNames"/>.</summary>
    public const string SoundPlay = "sound.play";

    /// <summary>Stops the phone sound playing on the PC, such as the ring once a call stops ringing.</summary>
    public const string SoundStop = "sound.stop";

    /// <summary>Stars (<see cref="AgentCommand.Value"/> true) or unstars a clip: GamingAutomation moves it into or out of the Starred folder.</summary>
    public const string ClipsStar = "clips.star";

    /// <summary>Renames a clip back to the name OBS gave it.</summary>
    public const string ClipsUndoName = "clips.undoName";

    /// <summary>Listens for a clip's name again, then renames it.</summary>
    public const string ClipsRetryName = "clips.retryName";

    /// <summary>Saves OBS's replay buffer now ("Bobo, clip that"); GamingAutomation's usual clip flow follows.</summary>
    public const string ClipsSave = "clips.save";

    /// <summary>Turns listening for "Bobo" on or off (<see cref="AgentCommand.Value"/>); off closes the mic.</summary>
    public const string VoiceSetEnabled = "voice.setEnabled";

    /// <summary>
    /// Listens once more without the wake word, for the answer to Bobo's question ("Are you
    /// sure?"): <see cref="AgentCommand.Mode"/> is the id the answer comes back under, as a
    /// <c>bobo.voice</c> heard (all of what was said) or missed.
    /// </summary>
    public const string VoiceListen = "voice.listen";

    /// <summary>Bobo says <see cref="AgentCommand.Text"/> out loud on the PC; <see cref="AgentCommand.Mode"/> is the moment's id.</summary>
    public const string VoiceSay = "voice.say";

    /// <summary>Opens an app or site from the agent's allowlist: <see cref="AgentCommand.Mode"/> is its key.</summary>
    public const string AppsOpen = "apps.open";

    /// <summary>
    /// Closes an app from the agent's allowlist (<see cref="AgentCommand.Mode"/> is its key):
    /// its windows are asked to close, and what's left after a few seconds is ended. A site
    /// closes the browser tab in front instead.
    /// </summary>
    public const string AppsClose = "apps.close";

    /// <summary>Closes the browser tab in front (Ctrl+W), only when a browser is the window in front.</summary>
    public const string BrowserCloseTab = "browser.closeTab";
}

/// <summary>
/// The values of <see cref="AgentCommand.Mode"/> for <c>sound.play</c>.
/// </summary>
public static class SoundNames
{
    /// <summary>A text arrived: a short ding, once.</summary>
    public const string Text = "text";

    /// <summary>The phone is ringing: a ringtone on a loop until <c>sound.stop</c>.</summary>
    public const string Ring = "ring";

    /// <summary>Bobo heard his name and is listening. Played by the agent itself, not sent by the Pi.</summary>
    public const string Listen = "listen";
}

/// <summary>
/// The values of <see cref="AgentCommand.Mode"/> for <c>display.setMode</c>.
/// </summary>
public static class DisplayModes
{
    /// <summary>Both monitors, extended as Windows last had them.</summary>
    public const string Both = "both";

    /// <summary>The second monitor detached, like Win+P.</summary>
    public const string MainOnly = "mainOnly";
}

/// <summary>
/// Base of every agent → Pi message.
/// </summary>
/// <param name="Type">The message type.</param>
public abstract record AgentMessage(string Type);

/// <summary>
/// A failed command's error.
/// </summary>
/// <param name="Code">One of <see cref="AgentErrorCodes"/>.</param>
/// <param name="Message">A human-readable description.</param>
/// <param name="RpcCode">Discord's numeric code, for RPC failures.</param>
/// <param name="DiscordState">The Discord client state, for <see cref="AgentErrorCodes.DiscordUnavailable"/>.</param>
public sealed record AgentError(string Code, string Message, int? RpcCode = null, string? DiscordState = null);

/// <summary>
/// The response to an <see cref="AgentCommand"/>.
/// </summary>
/// <param name="Id">The command's correlation ID.</param>
/// <param name="Ok">Whether it succeeded.</param>
/// <param name="Error">The failure, when <paramref name="Ok"/> is false.</param>
/// <param name="Snapshot">For <c>getState</c>, the snapshot.</param>
/// <param name="Sessions">For <c>audio.getSessions</c>, the apps.</param>
public sealed record ResponseMessage(
    string Id,
    bool Ok,
    AgentError? Error = null,
    SnapshotMessage? Snapshot = null,
    IReadOnlyList<AudioSessionDto>? Sessions = null)
    : AgentMessage(AgentProtocol.ResponseType);

/// <summary>
/// The full state, sent first on every link connection and in answer to <c>getState</c>.
/// </summary>
/// <param name="InstanceId">Identifies this agent process; seq restarts when it changes.</param>
/// <param name="Seq">The seq of the last event folded into this snapshot.</param>
/// <param name="State">The state.</param>
public sealed record SnapshotMessage(string InstanceId, long Seq, AgentStateDto State)
    : AgentMessage(AgentProtocol.SnapshotType);

/// <summary>
/// Base of every incremental state event.
/// </summary>
/// <param name="Type">The message type.</param>
/// <param name="Seq">This event's sequence number.</param>
public abstract record AgentEvent(string Type, long Seq) : AgentMessage(Type);

/// <summary>Discord client state changed.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Status">The new status.</param>
public sealed record AgentStatusEvent(long Seq, AgentStatusDto Status) : AgentEvent(AgentProtocol.AgentStatusType, Seq);

/// <summary>Self mute or deafen changed. Null settings mean unknown.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Settings">The new settings.</param>
public sealed record VoiceSettingsEvent(long Seq, VoiceSettingsDto? Settings) : AgentEvent(AgentProtocol.VoiceSettingsType, Seq);

/// <summary>Voice connection state transitioned. Repeats are never sent.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="State">Discord's state string, such as <c>VOICE_CONNECTED</c>; null if unknown.</param>
public sealed record ConnectionStateEvent(long Seq, string? State) : AgentEvent(AgentProtocol.ConnectionStateType, Seq);

/// <summary>The call or its participants changed. Null means not in a call.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Call">The full call state.</param>
public sealed record CallStateEvent(long Seq, CallDto? Call) : AgentEvent(AgentProtocol.CallStateType, Seq);

/// <summary>A participant started or stopped speaking.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="UserId">The participant.</param>
/// <param name="Speaking">Whether they are speaking.</param>
public sealed record SpeakingEvent(long Seq, string UserId, bool Speaking) : AgentEvent(AgentProtocol.SpeakingType, Seq);

/// <summary>A call is ringing.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Call">The ringing call.</param>
public sealed record IncomingCallEvent(long Seq, IncomingCallDto Call) : AgentEvent(AgentProtocol.IncomingCallType, Seq);

/// <summary>A ringing call stopped ringing.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="ChannelId">The call's channel.</param>
/// <param name="Reason">One of <see cref="IncomingCallEndReasons"/>.</param>
public sealed record IncomingCallEndedEvent(long Seq, string ChannelId, string Reason)
    : AgentEvent(AgentProtocol.IncomingCallEndedType, Seq);

/// <summary>The calls going on without the user changed. Always the full list.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Calls">Every known call the user is not in, most recent first.</param>
public sealed record OngoingCallsEvent(long Seq, IReadOnlyList<OngoingCallDto> Calls)
    : AgentEvent(AgentProtocol.OngoingCallsType, Seq);

/// <summary>
/// Discord showed a desktop notification for a message. It joins the front of the
/// recent list, which keeps <see cref="AgentProtocol.MaxNotifications"/>.
/// </summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Notification">The message.</param>
public sealed record NotificationEvent(long Seq, MessageNotificationDto Notification)
    : AgentEvent(AgentProtocol.NotificationType, Seq);

/// <summary>
/// The whole state the agent tracks.
/// </summary>
/// <param name="Status">Discord client status.</param>
/// <param name="VoiceSettings">Self mute and deafen; null if unknown.</param>
/// <param name="ConnectionState">Voice connection state; null if unknown.</param>
/// <param name="Call">The current call; null if not in one.</param>
/// <param name="IncomingCall">The ringing call; null if none.</param>
/// <param name="OngoingCalls">Calls going on without the user; null from agents that predate it.</param>
/// <param name="Notifications">Recent message notifications, most recent first; null from agents that predate it.</param>
/// <param name="Pc">The PC's audio and media; null from agents that predate it.</param>
public sealed record AgentStateDto(
    AgentStatusDto Status,
    VoiceSettingsDto? VoiceSettings,
    string? ConnectionState,
    CallDto? Call,
    IncomingCallDto? IncomingCall,
    IReadOnlyList<OngoingCallDto>? OngoingCalls = null,
    IReadOnlyList<MessageNotificationDto>? Notifications = null,
    PcStateDto? Pc = null);

/// <summary>
/// Discord client status.
/// </summary>
/// <param name="Discord">One of <see cref="DiscordClientStates"/>.</param>
/// <param name="User">The authenticated user, when ready.</param>
public sealed record AgentStatusDto(string Discord, DiscordUserDto? User);

/// <summary>
/// Self voice settings.
/// </summary>
/// <param name="Mute">Self mute.</param>
/// <param name="Deaf">Self deafen.</param>
public sealed record VoiceSettingsDto(bool Mute, bool Deaf);

/// <summary>
/// A Discord user.
/// </summary>
/// <param name="Id">The user's snowflake ID.</param>
/// <param name="Username">The unique username.</param>
/// <param name="DisplayName">The name to show.</param>
/// <param name="AvatarUrl">An avatar image URL.</param>
public sealed record DiscordUserDto(string Id, string Username, string DisplayName, string? AvatarUrl);

/// <summary>
/// The current call.
/// </summary>
/// <param name="ChannelId">The channel's snowflake ID.</param>
/// <param name="ChannelType">Discord channel type: 1 = DM, 3 = group DM, 2 = guild voice.</param>
/// <param name="GuildId">The guild, or null for DMs.</param>
/// <param name="Name">The channel name, if it has one.</param>
/// <param name="Participants">Everyone in the call, including the user.</param>
public sealed record CallDto(
    string ChannelId,
    int ChannelType,
    string? GuildId,
    string? Name,
    IReadOnlyList<ParticipantDto> Participants);

/// <summary>
/// One person in the call.
/// </summary>
/// <param name="User">Who they are.</param>
/// <param name="IsSelf">Whether this is the PC's own user.</param>
/// <param name="Volume">Local output volume for them, 0–200.</param>
/// <param name="Muted">Locally muted — only this user stops hearing them.</param>
/// <param name="SelfMute">They have muted their own microphone.</param>
/// <param name="SelfDeaf">They have deafened themselves.</param>
/// <param name="Speaking">Whether they are speaking right now.</param>
public sealed record ParticipantDto(
    DiscordUserDto User,
    bool IsSelf,
    double Volume,
    bool Muted,
    bool SelfMute,
    bool SelfDeaf,
    bool Speaking);

/// <summary>
/// A ringing call.
/// </summary>
/// <param name="ChannelId">The channel to pass to <c>answer</c>.</param>
/// <param name="From">The caller.</param>
/// <param name="ReceivedAt">When the agent saw the ring.</param>
/// <param name="ChannelType">1 = DM, 3 = group DM; null until the channel has been read.</param>
/// <param name="ChannelName">The group's own name; null for DMs and unnamed groups.</param>
public sealed record IncomingCallDto(
    string ChannelId,
    DiscordUserDto From,
    DateTimeOffset ReceivedAt,
    int? ChannelType = null,
    string? ChannelName = null);

/// <summary>
/// A DM or group call that is going on without the user: one they left, missed or
/// ignored. Discord reports nothing when someone rings the user back into such a call,
/// so this is how the Pi offers a way back in.
/// </summary>
/// <param name="ChannelId">The channel to pass to <c>answer</c>.</param>
/// <param name="ChannelType">1 = DM, 3 = group DM.</param>
/// <param name="Name">The group's own name; null for DMs and unnamed groups.</param>
/// <param name="Participants">Who is in it, never including the user.</param>
public sealed record OngoingCallDto(
    string ChannelId,
    int ChannelType,
    string? Name,
    IReadOnlyList<DiscordUserDto> Participants);

/// <summary>
/// A message Discord raised a desktop notification for: a DM, a group DM, or a server
/// message the user's notification settings let through.
/// </summary>
/// <param name="MessageId">The message's snowflake ID; unique, so the kiosk shows each once.</param>
/// <param name="ChannelId">Where it was posted.</param>
/// <param name="GuildId">The server, or null for DMs and groups.</param>
/// <param name="Author">Who wrote it.</param>
/// <param name="Title">Discord's notification title: the author, then the group or channel in brackets.</param>
/// <param name="Body">Discord's notification text, with mentions and emoji already rendered.</param>
/// <param name="Media">Images, GIFs and videos from its attachments and embeds, in order.</param>
/// <param name="ReceivedAt">When the agent saw it.</param>
public sealed record MessageNotificationDto(
    string MessageId,
    string ChannelId,
    string? GuildId,
    DiscordUserDto Author,
    string Title,
    string Body,
    IReadOnlyList<MessageMediaDto> Media,
    DateTimeOffset ReceivedAt);

/// <summary>
/// The kinds of <see cref="MessageMediaDto"/>.
/// </summary>
public static class MessageMediaKinds
{
    /// <summary>A still or animated image (an animated GIF plays as an image).</summary>
    public const string Image = "image";

    /// <summary>A video, played muted and looping. Discord sends Tenor and Giphy GIFs as these.</summary>
    public const string Video = "video";
}

/// <summary>
/// One image or video in a message.
/// </summary>
/// <param name="Kind">One of <see cref="MessageMediaKinds"/>.</param>
/// <param name="Url">Where to load it from. Always https, on Discord's own or a well-known GIF host.</param>
/// <param name="PosterUrl">A still to show while a video loads; null if none.</param>
/// <param name="Width">Its width in pixels, if known.</param>
/// <param name="Height">Its height in pixels, if known.</param>
/// <param name="IsSpoiler">Marked as a spoiler: shown blurred until tapped.</param>
public sealed record MessageMediaDto(
    string Kind,
    string Url,
    string? PosterUrl,
    int? Width,
    int? Height,
    bool IsSpoiler);

// ── The PC: audio and media ─────────────────────────────────────────────────────────
//
// Each PC event carries its whole section, so applying one never depends on the one
// before it. They share the seq with the Discord events above: one agent, one ordering.

/// <summary>The PC's audio changed: outputs, the default, or its volume.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Audio">The whole audio section; null if the agent can't read it.</param>
public sealed record AudioStateEvent(long Seq, AudioStateDto? Audio) : AgentEvent(AgentProtocol.AudioStateType, Seq);

/// <summary>The second monitor was attached, detached, plugged in or unplugged.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Display">The whole display section; null when no second monitor is configured.</param>
public sealed record DisplayStateEvent(long Seq, DisplayStateDto? Display) : AgentEvent(AgentProtocol.DisplayStateType, Seq);

/// <summary>A clip was saved, named, renamed, starred or deleted, or GamingAutomation came or went.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Clips">The whole clips section.</param>
public sealed record ClipsStateEvent(long Seq, ClipsStateDto? Clips) : AgentEvent(AgentProtocol.ClipsStateType, Seq);

/// <summary>
/// How loud the song Spotify is playing on the PC is right now, for Bobo's bop and the
/// equalizer behind him: each band 0–100, lowest first, about 30 times a second while it
/// plays.
/// Passed straight to the screen; not part of the PC's state, so it has no sequence
/// (Seq is 0) and is never stored.
/// </summary>
public sealed record AudioLevelsEvent(long Seq, int[] Levels) : AgentEvent(AgentProtocol.AudioLevelsType, Seq);

/// <summary>Listening for "Bobo" was turned on or off, or the allowlist changed.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Bobo">The whole voice section.</param>
public sealed record BoboStateEvent(long Seq, BoboStateDto? Bobo) : AgentEvent(AgentProtocol.BoboStateType, Seq);

/// <summary>
/// One moment of talking to Bobo: he heard his name (<see cref="BoboPhases.Listening"/>),
/// is working out what was said (<see cref="BoboPhases.Thinking"/>), heard a command
/// (<see cref="BoboPhases.Heard"/>, with <paramref name="Text"/>), or it came to nothing
/// (<see cref="BoboPhases.Missed"/>). Passed straight on like the levels: no sequence (0),
/// never stored.
/// </summary>
/// <param name="Seq">Always 0.</param>
/// <param name="Phase">One of <see cref="BoboPhases"/>.</param>
/// <param name="Id">The same for every phase of one wake.</param>
/// <param name="Text">With <see cref="BoboPhases.Heard"/>: the command, Bobo's name taken out.</param>
public sealed record BoboVoiceEvent(long Seq, string Phase, string Id, string? Text = null) : AgentEvent(AgentProtocol.BoboVoiceType, Seq);

/// <summary>
/// The values of <see cref="BoboVoiceEvent.Phase"/>.
/// </summary>
public static class BoboPhases
{
    /// <summary>The wake word fired: the chime played and the mic is taking the command.</summary>
    public const string Listening = "listening";

    /// <summary>Whisper is writing down what was said.</summary>
    public const string Thinking = "thinking";

    /// <summary>A command was heard.</summary>
    public const string Heard = "heard";

    /// <summary>Nothing came of it: no "Bobo" in what was said, or nothing said.</summary>
    public const string Missed = "missed";
}

/// <summary>What's playing on the PC changed.</summary>
/// <param name="Seq">Sequence number.</param>
/// <param name="Media">The session shown; null when no app has one.</param>
public sealed record MediaStateEvent(long Seq, MediaStateDto? Media) : AgentEvent(AgentProtocol.MediaStateType, Seq);

/// <summary>
/// The PC's own state, beside Discord's.
/// </summary>
/// <param name="Audio">Outputs and master volume; null if the agent can't read them.</param>
/// <param name="Media">What's playing; null when nothing has a media session.</param>
/// <param name="Display">The second monitor; null when none is configured, or from agents that predate it.</param>
/// <param name="Clips">GamingAutomation's recent clips; null from agents that predate it.</param>
/// <param name="Bobo">Listening for "Bobo"; null from agents that predate it.</param>
public sealed record PcStateDto(AudioStateDto? Audio, MediaStateDto? Media, DisplayStateDto? Display = null, ClipsStateDto? Clips = null, BoboStateDto? Bobo = null);

/// <summary>
/// Listening for "Bobo" on the PC's mic.
/// </summary>
/// <param name="Enabled">Whether it's turned on (the hub's setting).</param>
/// <param name="Listening">Whether the mic is open and the wake word running.</param>
/// <param name="Problem">Why it isn't listening although enabled (no mic, a model missing); null otherwise.</param>
/// <param name="Apps">What "open …" can start: the agent's allowlist, keys and labels only.</param>
public sealed record BoboStateDto(bool Enabled, bool Listening, string? Problem, IReadOnlyList<BoboAppDto> Apps)
{
    /// <inheritdoc />
    public bool Equals(BoboStateDto? other)
    {
        return other is not null && Enabled == other.Enabled && Listening == other.Listening
            && Problem == other.Problem && Apps.SequenceEqual(other.Apps);
    }

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Enabled, Listening, Problem, Apps.Count);
}

/// <summary>
/// One allowlisted app or site.
/// </summary>
/// <param name="Key">What the Pi sends back to open it, such as "valorant".</param>
/// <param name="Label">How Bobo says it, such as "Valorant".</param>
/// <param name="Aliases">Other ways of saying it, such as "val".</param>
public sealed record BoboAppDto(string Key, string Label, IReadOnlyList<string> Aliases)
{
    /// <inheritdoc />
    public bool Equals(BoboAppDto? other)
    {
        return other is not null && Key == other.Key && Label == other.Label && Aliases.SequenceEqual(other.Aliases);
    }

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Key, Label);
}

/// <summary>
/// The second monitor, the one "Main only" detaches.
/// </summary>
/// <param name="SecondName">Its name, such as "24G1WG4".</param>
/// <param name="IsConnected">Whether Windows sees it plugged in.</param>
/// <param name="IsActive">Whether Windows is driving it: false when detached.</param>
public sealed record DisplayStateDto(string SecondName, bool IsConnected, bool IsActive);

/// <summary>
/// The PC's outputs and the default output's volume.
/// </summary>
/// <param name="Outputs">Every active output: the labelled ones first, in configured order, then the rest by name.</param>
/// <param name="Volume">The default output's master volume, 0–100.</param>
/// <param name="Muted">Whether the default output is muted.</param>
public sealed record AudioStateDto(IReadOnlyList<AudioOutputDto> Outputs, int Volume, bool Muted)
{
    /// <inheritdoc />
    public bool Equals(AudioStateDto? other)
    {
        return other is not null
               && Volume == other.Volume
               && Muted == other.Muted
               && Outputs.SequenceEqual(other.Outputs);
    }

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Volume, Muted, Outputs.Count);
}

/// <summary>
/// One output device.
/// </summary>
/// <param name="Id">Windows' endpoint ID; pass it to <c>audio.setOutput</c>.</param>
/// <param name="Name">Windows' name for it, such as "Headphones (High Definition Audio Device)".</param>
/// <param name="Label">The short name configured for it on the PC, such as "Speakers"; null if none.
/// Labelled outputs are the pair the hub's one-tap switch flips between.</param>
/// <param name="IsDefault">Whether it is the default output.</param>
public sealed record AudioOutputDto(string Id, string Name, string? Label, bool IsDefault);

/// <summary>
/// One app's audio on the default output, for the mixer.
/// </summary>
/// <param name="Id">Stable while the app runs; pass it to the <c>audio.setSession*</c> commands.</param>
/// <param name="Name">The app's name.</param>
/// <param name="Volume">Its volume, 0–100.</param>
/// <param name="Muted">Whether it is muted.</param>
/// <param name="IsActive">Whether it is making sound right now.</param>
public sealed record AudioSessionDto(string Id, string Name, int Volume, bool Muted, bool IsActive);

/// <summary>
/// The media session the hub shows: the one Windows' media keys control if it's playing,
/// otherwise any that is playing, otherwise the paused one Windows considers current.
/// </summary>
/// <param name="AppName">The app's name, such as "Chrome".</param>
/// <param name="Title">The track or video title.</param>
/// <param name="Artist">The artist or channel, if given.</param>
/// <param name="AlbumTitle">The album, if given.</param>
/// <param name="IsPlaying">Whether it is playing.</param>
/// <param name="CanPlayPause">Whether play/pause works.</param>
/// <param name="CanNext">Whether skipping forward works.</param>
/// <param name="CanPrevious">Whether skipping back works.</param>
/// <param name="IsSpotify">Whether this is the Spotify app, whose richer state comes from Spotify's API.</param>
/// <param name="ArtworkJpeg">The artwork as a small base64 JPEG; null if none.</param>
public sealed record MediaStateDto(
    string AppName,
    string Title,
    string? Artist,
    string? AlbumTitle,
    bool IsPlaying,
    bool CanPlayPause,
    bool CanNext,
    bool CanPrevious,
    bool IsSpotify,
    string? ArtworkJpeg);

// ── Clips: GamingAutomation's OBS replays ───────────────────────────────────────────

/// <summary>
/// The values of <see cref="ClipDto.Save"/>.
/// </summary>
public static class ClipSaveStates
{
    /// <summary>OBS is still writing the file.</summary>
    public const string Saving = "saving";

    /// <summary>The file is complete.</summary>
    public const string Saved = "saved";

    /// <summary>OBS never finished it, or it ended up empty.</summary>
    public const string Failed = "failed";
}

/// <summary>
/// The values of <see cref="ClipDto.Naming"/>: what clip naming by voice is doing.
/// </summary>
public static class ClipNamingStates
{
    /// <summary>Waiting for the user to start talking, for <see cref="ClipDto.ListenMs"/>.</summary>
    public const string Listening = "listening";

    /// <summary>The user is saying the name.</summary>
    public const string Talking = "talking";

    /// <summary>whisper is turning it into text.</summary>
    public const string Transcribing = "transcribing";
}

/// <summary>
/// GamingAutomation's recent clips.
/// </summary>
/// <param name="Connected">Whether GamingAutomation is connected to the agent; without it the list is the last known one and nothing can be changed.</param>
/// <param name="Clips">Newest first, at most <see cref="AgentProtocol.MaxClips"/>.</param>
public sealed record ClipsStateDto(bool Connected, IReadOnlyList<ClipDto> Clips)
{
    /// <inheritdoc />
    public bool Equals(ClipsStateDto? other)
    {
        return other is not null && Connected == other.Connected && Clips.SequenceEqual(other.Clips);
    }

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Connected, Clips.Count);
}

/// <summary>
/// One clip.
/// </summary>
/// <param name="Id">The clip's original file name without the extension, such as "Replay 2026-12-09 18-23-51". It survives renames and moves.</param>
/// <param name="FileName">The file's name now.</param>
/// <param name="Name">The spoken name; null if it has none.</param>
/// <param name="Game">The game that was running when it was saved, such as "VALORANT"; null if none or unknown.</param>
/// <param name="SavedAt">When OBS saved it.</param>
/// <param name="Bytes">The file's size, once saved.</param>
/// <param name="Starred">Whether it's in the Starred folder.</param>
/// <param name="Save">One of <see cref="ClipSaveStates"/>.</param>
/// <param name="Naming">One of <see cref="ClipNamingStates"/> while naming by voice is busy with it; null otherwise.</param>
/// <param name="ListenMs">While <see cref="ClipNamingStates.Listening"/>: how long it waits for the user to start talking.</param>
/// <param name="ThumbnailJpeg">A small frame of the video as a base64 JPEG; null until it has been made.</param>
public sealed record ClipDto(
    string Id,
    string FileName,
    string? Name,
    string? Game,
    DateTimeOffset SavedAt,
    long? Bytes,
    bool Starred,
    string Save,
    string? Naming,
    int? ListenMs,
    string? ThumbnailJpeg);
