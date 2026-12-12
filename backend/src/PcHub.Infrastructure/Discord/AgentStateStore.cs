using System.Security.Cryptography;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using PcHub.Core.Configuration;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;

namespace PcHub.Infrastructure.Discord;

/// <summary>
/// What <see cref="AgentStateStore.Apply"/> did with a message.
/// </summary>
public enum ApplyResult
{
    /// <summary>The message was applied.</summary>
    Applied,

    /// <summary>The message was older than the current state and discarded.</summary>
    Ignored,

    /// <summary>
    /// The message was applied, but the sequence had a gap or no snapshot preceded it;
    /// the caller should request a fresh snapshot.
    /// </summary>
    ResyncRequired
}

/// <summary>
/// The Pi's copy of the agent's state, and the source of every
/// <see cref="DiscordStateResponse"/> and <see cref="PcStateResponse"/>.
/// <para>
/// Discord and the PC are two views of one agent state with one seq, so one ordering
/// check covers both. Each view is pushed to its own subscribers, and only when its half
/// of the state changed: a volume drag doesn't resend the Discord call.
/// </para>
/// <para>
/// The ordering guarantee (audit P1-8) lives here. Each agent event carries a seq; an
/// event at or below the last applied seq is discarded, and so is a snapshot older than
/// the current state. A late frame — a slow <c>getState</c> response, say — therefore
/// cannot overwrite fresher state.
/// </para>
/// <para>
/// While the link is down the last known state is kept, but marked stale, and the parts
/// that cannot be trusted at all — a ringing call, who is speaking — are cleared.
/// </para>
/// </summary>
public class AgentStateStore : IDiscordStateStream, IPcStateStream, IPcLevelsStream
{
    /// <summary>Where the kiosk loads the PC's media artwork from.</summary>
    public const string ArtworkPath = "/api/pc/media/artwork";

    /// <summary>Where the kiosk loads clip thumbnails from: this, the escaped clip id, then <c>/thumbnail</c>.</summary>
    public const string ClipsPath = "/api/pc/clips/";

    private readonly object Gate = new();
    private readonly List<Subscription<DiscordStateResponse>> DiscordSubscribers = new();
    private readonly List<Subscription<PcStateResponse>> PcSubscribers = new();
    private readonly List<Subscription<PcLevels>> LevelSubscribers = new();
    private readonly TimeProvider Clock;

    private string? InstanceId;
    private long LastSeq;
    private AgentStateDto? State;
    private bool Synced;
    private DiscordAgentLinkState Link;
    private DateTimeOffset? LastSeenAt;
    private byte[]? Artwork;
    private string? ArtworkVersion;
    private Dictionary<string, (byte[] Bytes, string Version)> Thumbnails = new();
    private DateTimeOffset? WakeSentAt;
    private readonly PcOptions PcSettings;
    private PcBoboMoment? BoboMoment;

    /// <summary>
    /// Initializes a new instance of the <see cref="AgentStateStore"/> class.
    /// </summary>
    /// <param name="options">The Discord agent options.</param>
    /// <param name="timeProvider">The time provider; defaults to the system clock.</param>
    /// <param name="pcOptions">The PC's power settings; none means "Turn on PC" is off.</param>
    public AgentStateStore(
        IOptions<DiscordAgentOptions> options,
        TimeProvider? timeProvider = null,
        IOptions<PcOptions>? pcOptions = null)
    {
        Clock = timeProvider ?? TimeProvider.System;
        PcSettings = pcOptions?.Value ?? new PcOptions();
        Link = options.Value.Enabled ? DiscordAgentLinkState.Offline : DiscordAgentLinkState.Disabled;
    }

    /// <summary>
    /// The current link state.
    /// </summary>
    public DiscordAgentLinkState LinkState
    {
        get
        {
            lock (Gate)
            {
                return Link;
            }
        }
    }

    /// <summary>
    /// Builds the current Discord state.
    /// </summary>
    /// <returns>The state.</returns>
    public DiscordStateResponse GetDiscordState()
    {
        lock (Gate)
        {
            return BuildLocked();
        }
    }

    /// <summary>
    /// Builds the current PC state.
    /// </summary>
    /// <returns>The state.</returns>
    public PcStateResponse GetPcState()
    {
        lock (Gate)
        {
            return BuildPcLocked();
        }
    }

    /// <summary>
    /// Records that a wake packet went out: the PC view says "Waking…" until the agent
    /// connects or the wait runs out.
    /// </summary>
    public void MarkWakeSent()
    {
        lock (Gate)
        {
            WakeSentAt = Clock.GetUtcNow();
            PublishLocked(discord: false, pc: true);
        }
    }

    /// <summary>
    /// The current media artwork.
    /// </summary>
    /// <param name="version">The version from the artwork URL.</param>
    /// <returns>The JPEG, or null if there is none at that version.</returns>
    public byte[]? GetArtwork(string? version)
    {
        lock (Gate)
        {
            return Artwork != null && version == ArtworkVersion ? Artwork : null;
        }
    }

    /// <summary>
    /// A clip's thumbnail.
    /// </summary>
    /// <param name="clipId">The clip.</param>
    /// <param name="version">The version from the thumbnail URL.</param>
    /// <returns>The JPEG, or null if there is none at that version.</returns>
    public byte[]? GetClipThumbnail(string clipId, string? version)
    {
        lock (Gate)
        {
            return Thumbnails.TryGetValue(clipId, out var thumbnail) && thumbnail.Version == version ? thumbnail.Bytes : null;
        }
    }

    /// <summary>
    /// Applies a snapshot or event from the agent.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>What was done with it.</returns>
    public ApplyResult Apply(AgentMessage message)
    {
        lock (Gate)
        {
            switch (message)
            {
                case SnapshotMessage snapshot:
                    if (snapshot.InstanceId == InstanceId && snapshot.Seq < LastSeq)
                    {
                        return ApplyResult.Ignored;
                    }

                    InstanceId = snapshot.InstanceId;
                    LastSeq = snapshot.Seq;
                    State = snapshot.State;
                    Synced = true;
                    UpdateArtworkLocked(State.Pc?.Media);
                    UpdateThumbnailsLocked(State.Pc?.Clips);
                    PublishLocked(discord: true, pc: true);
                    return ApplyResult.Applied;

                case AgentEvent evt:
                    if (State == null || !Synced)
                    {
                        return ApplyResult.ResyncRequired;
                    }

                    if (evt.Seq <= LastSeq)
                    {
                        return ApplyResult.Ignored;
                    }

                    var gap = evt.Seq > LastSeq + 1;
                    LastSeq = evt.Seq;
                    State = Fold(State, evt);

                    var isPc = evt is AudioStateEvent or MediaStateEvent or DisplayStateEvent or ClipsStateEvent or BoboStateEvent;
                    if (evt is MediaStateEvent media)
                    {
                        UpdateArtworkLocked(media.Media);
                    }

                    if (evt is ClipsStateEvent clips)
                    {
                        UpdateThumbnailsLocked(clips.Clips);
                    }

                    PublishLocked(discord: !isPc, pc: isPc);
                    return gap ? ApplyResult.ResyncRequired : ApplyResult.Applied;

                default:
                    return ApplyResult.Ignored;
            }
        }
    }

    /// <summary>
    /// Records a change in the link to the agent.
    /// </summary>
    /// <param name="link">The new link state.</param>
    public void SetLink(DiscordAgentLinkState link)
    {
        lock (Gate)
        {
            if (Link == link)
            {
                return;
            }

            Link = link;

            // A new connection must deliver a snapshot before its state counts as live.
            Synced = false;

            // The PC is up: whatever woke it, it isn't waking any more.
            if (link == DiscordAgentLinkState.Connected)
            {
                WakeSentAt = null;
            }

            if (link != DiscordAgentLinkState.Connected && State != null)
            {
                State = State with
                {
                    // Whatever was playing can't be trusted once the PC stops answering, nor
                    // a clip being named; the clips themselves are still on the PC.
                    Pc = State.Pc == null ? null : State.Pc with
                    {
                        Media = null,
                        Clips = State.Pc.Clips == null ? null : State.Pc.Clips with
                        {
                            Connected = false,
                            Clips = State.Pc.Clips.Clips.Select(c => c with { Naming = null, ListenMs = null }).ToList()
                        }
                    },
                    IncomingCall = null,
                    OngoingCalls = null,
                    Call = State.Call == null
                        ? null
                        : State.Call with
                        {
                            Participants = State.Call.Participants.Select(p => p with { Speaking = false }).ToList()
                        }
                };
            }

            PublishLocked(discord: true, pc: true);
        }
    }

    /// <summary>
    /// Records that something was received from the agent.
    /// </summary>
    public void Touch()
    {
        lock (Gate)
        {
            LastSeenAt = Clock.GetUtcNow();
        }
    }

    /// <inheritdoc />
    public IDiscordStateSubscription Subscribe()
    {
        lock (Gate)
        {
            var subscription = new Subscription<DiscordStateResponse>(this, DiscordSubscribers);
            DiscordSubscribers.Add(subscription);
            subscription.Channel.Writer.TryWrite(BuildLocked());
            return subscription;
        }
    }

    /// <inheritdoc />
    IPcStateSubscription IPcStateStream.Subscribe()
    {
        lock (Gate)
        {
            var subscription = new Subscription<PcStateResponse>(this, PcSubscribers);
            PcSubscribers.Add(subscription);
            subscription.Channel.Writer.TryWrite(BuildPcLocked());
            return subscription;
        }
    }

    /// <summary>The most bands of music levels passed on.</summary>
    private const int MaxLevelBands = 32;

    /// <summary>
    /// Raised when a screen starts watching the music levels and none was, so the PC can
    /// be told to start listening at once. Raised outside the store's lock.
    /// </summary>
    public event Action? LevelsWatchStarted;

    /// <summary>Whether any screen is watching the music levels.</summary>
    public bool IsLevelsWatched
    {
        get
        {
            lock (Gate)
            {
                return LevelSubscribers.Count > 0;
            }
        }
    }

    /// <inheritdoc />
    public IPcLevelsSubscription SubscribeLevels()
    {
        Subscription<PcLevels> subscription;
        bool first;
        lock (Gate)
        {
            first = LevelSubscribers.Count == 0;
            subscription = new Subscription<PcLevels>(this, LevelSubscribers);
            LevelSubscribers.Add(subscription);
        }

        if (first)
        {
            LevelsWatchStarted?.Invoke();
        }

        return subscription;
    }

    /// <summary>
    /// Raised (on the link's thread) for each moment of talking to Bobo the agent reports:
    /// the voice command runner acts on them.
    /// </summary>
    public event Action<BoboVoiceEvent>? BoboVoiceReceived;

    /// <summary>
    /// Passes on a moment of talking to Bobo. Not state: it isn't stored or sequenced.
    /// </summary>
    /// <param name="voice">The moment; ignored when null.</param>
    public void ReceiveBoboVoice(BoboVoiceEvent? voice)
    {
        if (voice != null)
        {
            BoboVoiceReceived?.Invoke(voice);
        }
    }

    /// <summary>
    /// Sets (or clears, with null) what Bobo is doing with the latest thing said to him,
    /// and pushes it to the screens.
    /// </summary>
    /// <param name="moment">The moment.</param>
    public void SetBoboMoment(PcBoboMoment? moment)
    {
        lock (Gate)
        {
            BoboMoment = moment;
            PublishLocked(discord: false, pc: true);
        }
    }

    /// <summary>
    /// Clears the moment only if it's still <paramref name="moment"/>, not a newer one.
    /// </summary>
    /// <param name="moment">The moment that has run its time.</param>
    public void ClearBoboMoment(PcBoboMoment moment)
    {
        lock (Gate)
        {
            if (ReferenceEquals(BoboMoment, moment))
            {
                BoboMoment = null;
                PublishLocked(discord: false, pc: true);
            }
        }
    }

    /// <summary>
    /// The current moment's id, or null; for clearing only the moment that's still showing.
    /// </summary>
    public string? BoboMomentId
    {
        get
        {
            lock (Gate)
            {
                return BoboMoment?.Id;
            }
        }
    }

    /// <summary>
    /// The agent's voice section as last received: whether it's listening, and its app
    /// allowlist. Null before an agent that can listen has connected.
    /// </summary>
    public BoboStateDto? BoboState
    {
        get
        {
            lock (Gate)
            {
                return State?.Pc?.Bobo;
            }
        }
    }

    /// <summary>
    /// Whether the agent is connected and its state is in sync, so commands can reach it.
    /// </summary>
    public bool IsLive
    {
        get
        {
            lock (Gate)
            {
                return Link == DiscordAgentLinkState.Connected && Synced;
            }
        }
    }

    /// <summary>The PC's clips as last received; null without them.</summary>
    public ClipsStateDto? ClipsState
    {
        get
        {
            lock (Gate)
            {
                return State?.Pc?.Clips;
            }
        }
    }

    /// <summary>
    /// Passes the PC's music levels to whoever is watching; they are never stored.
    /// </summary>
    /// <param name="levels">Each band as the agent sent them, lowest first.</param>
    public void PublishLevels(IReadOnlyList<int>? levels)
    {
        if (levels is not { Count: > 0 and <= MaxLevelBands })
        {
            return;
        }

        var clean = new PcLevels { Levels = levels.Select(level => Math.Clamp(level, 0, 100)).ToArray() };
        lock (Gate)
        {
            foreach (var subscriber in LevelSubscribers)
            {
                subscriber.Channel.Writer.TryWrite(clean);
            }
        }
    }

    private void Unsubscribe<T>(Subscription<T> subscription, List<Subscription<T>> list)
    {
        lock (Gate)
        {
            list.Remove(subscription);
        }

        subscription.Channel.Writer.TryComplete();
    }

    private void PublishLocked(bool discord, bool pc)
    {
        if (discord && DiscordSubscribers.Count > 0)
        {
            var state = BuildLocked();
            foreach (var subscriber in DiscordSubscribers)
            {
                subscriber.Channel.Writer.TryWrite(state);
            }
        }

        if (pc && PcSubscribers.Count > 0)
        {
            var state = BuildPcLocked();
            foreach (var subscriber in PcSubscribers)
            {
                subscriber.Channel.Writer.TryWrite(state);
            }
        }
    }

    /// <summary>
    /// Keeps the artwork's bytes here rather than in the state the kiosk receives, and
    /// gives it a version from its content: the URL changes exactly when the picture does.
    /// </summary>
    private void UpdateArtworkLocked(MediaStateDto? media)
    {
        if (media?.ArtworkJpeg == null)
        {
            Artwork = null;
            ArtworkVersion = null;
            return;
        }

        try
        {
            var bytes = Convert.FromBase64String(media.ArtworkJpeg);
            Artwork = bytes;
            ArtworkVersion = Convert.ToHexString(SHA256.HashData(bytes), 0, 8).ToLowerInvariant();
        }
        catch (FormatException)
        {
            Artwork = null;
            ArtworkVersion = null;
        }
    }

    /// <summary>
    /// Keeps each clip's thumbnail bytes here, like the artwork, versioned by content.
    /// </summary>
    private void UpdateThumbnailsLocked(ClipsStateDto? clips)
    {
        var next = new Dictionary<string, (byte[] Bytes, string Version)>(StringComparer.Ordinal);
        foreach (var clip in clips?.Clips ?? Array.Empty<ClipDto>())
        {
            if (clip.ThumbnailJpeg == null)
            {
                continue;
            }

            try
            {
                var bytes = Convert.FromBase64String(clip.ThumbnailJpeg);
                next[clip.Id] = (bytes, Convert.ToHexString(SHA256.HashData(bytes), 0, 8).ToLowerInvariant());
            }
            catch (FormatException)
            {
                // No picture for this one.
            }
        }

        Thumbnails = next;
    }

    private PcStateResponse BuildPcLocked()
    {
        var live = Link == DiscordAgentLinkState.Connected && Synced;
        var audio = State?.Pc?.Audio;
        var media = live ? State?.Pc?.Media : null;

        var display = State?.Pc?.Display;
        var waking = WakeSentAt != null
                     && Clock.GetUtcNow() - WakeSentAt < TimeSpan.FromSeconds(PcSettings.WakeTimeoutSeconds)
            ? WakeSentAt
            : null;

        return new PcStateResponse
        {
            Agent = new PcAgentStatus { Link = Link, LastSeenAt = LastSeenAt },
            IsStale = !live,
            Power = new PcPower
            {
                CanWake = Pc.WakeOnLan.ParseMac(PcSettings.MacAddress) != null,
                WakeSentAt = waking
            },
            Display = display == null ? null : new PcDisplay
            {
                SecondName = display.SecondName,
                IsConnected = display.IsConnected,
                IsActive = display.IsActive
            },
            Audio = audio == null ? null : new PcAudio
            {
                Outputs = audio.Outputs.Select(o => new PcAudioOutput
                {
                    Id = o.Id,
                    Name = o.Name,
                    Label = o.Label,
                    IsDefault = o.IsDefault
                }).ToList(),
                Volume = audio.Volume,
                IsMuted = audio.Muted
            },
            Clips = State?.Pc?.Clips is not { } clips ? null : new PcClips
            {
                IsConnected = live && clips.Connected,
                Items = clips.Clips.Select(c => new PcClip
                {
                    Id = c.Id,
                    FileName = c.FileName,
                    Name = c.Name,
                    Game = c.Game,
                    SavedAt = c.SavedAt,
                    Bytes = c.Bytes,
                    IsStarred = c.Starred,
                    Save = c.Save,
                    Naming = live ? c.Naming : null,
                    ListenMs = live ? c.ListenMs : null,
                    ThumbnailUrl = Thumbnails.TryGetValue(c.Id, out var thumbnail)
                        ? $"{ClipsPath}{Uri.EscapeDataString(c.Id)}/thumbnail?v={thumbnail.Version}"
                        : null
                }).ToList()
            },
            Bobo = State?.Pc?.Bobo is not { } bobo ? null : new PcBobo
            {
                IsEnabled = bobo.Enabled,
                IsListening = live && bobo.Listening,
                Problem = bobo.Problem,
                Moment = live ? BoboMoment : null
            },
            Media = media == null ? null : new PcMedia
            {
                AppName = media.AppName,
                Title = media.Title,
                Artist = media.Artist,
                AlbumTitle = media.AlbumTitle,
                IsPlaying = media.IsPlaying,
                CanPlayPause = media.CanPlayPause,
                CanNext = media.CanNext,
                CanPrevious = media.CanPrevious,
                IsSpotify = media.IsSpotify,
                ArtworkUrl = ArtworkVersion == null ? null : $"{ArtworkPath}?v={ArtworkVersion}"
            }
        };
    }

    private static AgentStateDto Fold(AgentStateDto state, AgentEvent evt)
    {
        return evt switch
        {
            AgentStatusEvent status => state with { Status = status.Status },
            VoiceSettingsEvent settings => state with { VoiceSettings = settings.Settings },
            ConnectionStateEvent connection => state with { ConnectionState = connection.State },
            CallStateEvent call => state with { Call = call.Call },
            SpeakingEvent speaking when state.Call != null => state with
            {
                Call = state.Call with
                {
                    Participants = state.Call.Participants
                        .Select(p => p.User.Id == speaking.UserId ? p with { Speaking = speaking.Speaking } : p)
                        .ToList()
                }
            },
            IncomingCallEvent incoming => state with { IncomingCall = incoming.Call },
            IncomingCallEndedEvent ended when state.IncomingCall?.ChannelId == ended.ChannelId =>
                state with { IncomingCall = null },
            OngoingCallsEvent ongoing => state with { OngoingCalls = ongoing.Calls },
            AudioStateEvent audio => state with { Pc = (state.Pc ?? new PcStateDto(null, null)) with { Audio = audio.Audio } },
            MediaStateEvent media => state with { Pc = (state.Pc ?? new PcStateDto(null, null)) with { Media = media.Media } },
            DisplayStateEvent display => state with { Pc = (state.Pc ?? new PcStateDto(null, null)) with { Display = display.Display } },
            ClipsStateEvent clips => state with { Pc = (state.Pc ?? new PcStateDto(null, null)) with { Clips = clips.Clips } },
            BoboStateEvent bobo => state with { Pc = (state.Pc ?? new PcStateDto(null, null)) with { Bobo = bobo.Bobo } },
            NotificationEvent notification => state with
            {
                Notifications = new[] { notification.Notification }
                    .Concat((state.Notifications ?? Array.Empty<MessageNotificationDto>())
                        .Where(n => n.MessageId != notification.Notification.MessageId))
                    .Take(AgentProtocol.MaxNotifications)
                    .ToList()
            },
            _ => state
        };
    }

    private DiscordStateResponse BuildLocked()
    {
        var live = Link == DiscordAgentLinkState.Connected && Synced;
        var state = State;

        return new DiscordStateResponse
        {
            Agent = new DiscordAgentStatus
            {
                Link = Link,
                Discord = live && state != null ? ParseClientState(state.Status.Discord) : DiscordClientState.Unknown,
                LastSeenAt = LastSeenAt,
                User = MapUser(state?.Status.User)
            },
            IsStale = !live,
            SelfMute = state?.VoiceSettings?.Mute,
            SelfDeaf = state?.VoiceSettings?.Deaf,
            ConnectionState = ParseConnectionState(state?.ConnectionState),
            Call = state?.Call == null ? null : new DiscordCall
            {
                ChannelId = state.Call.ChannelId,
                ChannelType = state.Call.ChannelType,
                Name = state.Call.Name,
                Participants = state.Call.Participants.Select(p => new DiscordParticipant
                {
                    User = MapUser(p.User)!,
                    IsSelf = p.IsSelf,
                    Volume = p.Volume,
                    IsMuted = p.Muted,
                    IsSelfMuted = p.SelfMute,
                    IsSelfDeafened = p.SelfDeaf,
                    IsSpeaking = p.Speaking
                }).ToList()
            },
            IncomingCall = state?.IncomingCall == null ? null : new DiscordIncomingCall
            {
                ChannelId = state.IncomingCall.ChannelId,
                Caller = MapUser(state.IncomingCall.From)!,
                ReceivedAt = state.IncomingCall.ReceivedAt,
                ChannelType = state.IncomingCall.ChannelType,
                ChannelName = state.IncomingCall.ChannelName
            },
            OngoingCalls = state?.OngoingCalls?.Select(c => new DiscordOngoingCall
            {
                ChannelId = c.ChannelId,
                ChannelType = c.ChannelType,
                Name = c.Name,
                Participants = c.Participants.Select(p => MapUser(p)!).ToList()
            }).ToList() ?? new List<DiscordOngoingCall>(),
            Notifications = state?.Notifications?.Select(n => new DiscordNotification
            {
                Id = n.MessageId,
                ChannelId = n.ChannelId,
                GuildId = n.GuildId,
                Author = MapUser(n.Author)!,
                Title = n.Title,
                Body = n.Body,
                Media = n.Media.Select(m => new DiscordMessageMedia
                {
                    Kind = m.Kind,
                    Url = m.Url,
                    PosterUrl = m.PosterUrl,
                    Width = m.Width,
                    Height = m.Height,
                    IsSpoiler = m.IsSpoiler
                }).ToList(),
                ReceivedAt = n.ReceivedAt
            }).ToList() ?? new List<DiscordNotification>()
        };
    }

    private static DiscordUser? MapUser(DiscordUserDto? user)
    {
        return user == null
            ? null
            : new DiscordUser
            {
                Id = user.Id,
                Username = user.Username,
                DisplayName = user.DisplayName,
                AvatarUrl = user.AvatarUrl
            };
    }

    /// <summary>
    /// Maps the agent's client state string to the enum.
    /// </summary>
    /// <param name="value">For example <c>needsAuthorization</c>.</param>
    /// <returns>The state, or <see cref="DiscordClientState.Unknown"/>.</returns>
    public static DiscordClientState ParseClientState(string? value)
    {
        return Enum.TryParse<DiscordClientState>(value, ignoreCase: true, out var parsed)
            ? parsed
            : DiscordClientState.Unknown;
    }

    /// <summary>
    /// Maps Discord's voice connection state string to the enum.
    /// </summary>
    /// <param name="value">For example <c>VOICE_CONNECTED</c>.</param>
    /// <returns>The state, or <see cref="DiscordConnectionState.Unknown"/>.</returns>
    public static DiscordConnectionState ParseConnectionState(string? value)
    {
        return value != null
               && Enum.TryParse<DiscordConnectionState>(value.Replace("_", string.Empty), ignoreCase: true, out var parsed)
            ? parsed
            : DiscordConnectionState.Unknown;
    }

    /// <summary>
    /// One subscriber. Capacity 1, dropping the oldest: only the latest state matters.
    /// </summary>
    private sealed class Subscription<T> : IDiscordStateSubscription, IPcStateSubscription, IPcLevelsSubscription
    {
        private readonly AgentStateStore Owner;
        private readonly List<Subscription<T>> List;
        private int Disposed;

        public Subscription(AgentStateStore owner, List<Subscription<T>> list)
        {
            Owner = owner;
            List = list;
        }

        public Channel<T> Channel { get; } = System.Threading.Channels.Channel.CreateBounded<T>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        // Each subscription is only ever handed out through the interface matching its T.
        ChannelReader<DiscordStateResponse> IDiscordStateSubscription.Updates => (ChannelReader<DiscordStateResponse>)(object)Channel.Reader;

        ChannelReader<PcStateResponse> IPcStateSubscription.Updates => (ChannelReader<PcStateResponse>)(object)Channel.Reader;

        ChannelReader<PcLevels> IPcLevelsSubscription.Updates => (ChannelReader<PcLevels>)(object)Channel.Reader;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref Disposed, 1) == 0)
            {
                Owner.Unsubscribe(this, List);
            }
        }
    }
}
