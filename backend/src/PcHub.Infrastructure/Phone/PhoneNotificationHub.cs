using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PcHub.Core.Configuration;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;

namespace PcHub.Infrastructure.Phone;

/// <summary>
/// In-memory fan-out of phone notifications to every open screen, plus the texts (and
/// missed calls) still unread on the phone, and the call ringing now.
/// </summary>
public sealed class PhoneNotificationHub : IPhoneNotificationHub
{
    /// <summary>Longest text kept; a popup shows three lines of it anyway.</summary>
    internal const int MaxBodyLength = 500;

    /// <summary>Longest sender name kept.</summary>
    internal const int MaxTitleLength = 120;

    /// <summary>Events a slow screen may fall behind by before the oldest are dropped.</summary>
    private const int SubscriberCapacity = 32;

    /// <summary>Most missed texts kept; older ones are forgotten.</summary>
    internal const int MaxMissed = 50;

    /// <summary>How long a missed text is kept before it's forgotten.</summary>
    internal static readonly TimeSpan MissedLifetime = TimeSpan.FromHours(24);

    /// <summary>
    /// The longest a call is taken to ring. iOS gives up well before this; it only keeps
    /// a call whose end never arrived (the phone went out of range) from being replayed
    /// to a screen that connects later.
    /// </summary>
    internal static readonly TimeSpan RingLifetime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long a battery level is trusted without being heard again. The bridge re-sends
    /// it every minute, so this only matters when the bridge itself has stopped.
    /// </summary>
    internal static readonly TimeSpan BatteryLifetime = TimeSpan.FromMinutes(3);

    /// <summary>What a missed call says when the phone gives only the caller.</summary>
    internal const string MissedCallText = "Missed call";

    private readonly object Gate = new();
    private readonly List<Subscription> Subscribers = new();
    private readonly List<MissedText> Missed = new();
    private readonly HashSet<string> AllowedApps;
    private readonly bool ShowCalls;
    private Ringing? CurrentCall;
    private int? BatteryPercentage;
    private DateTimeOffset BatteryHeardAt;
    private readonly IContactPhotoStore Photos;
    private readonly TimeProvider Clock;
    private readonly ILogger<PhoneNotificationHub> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhoneNotificationHub"/> class.
    /// </summary>
    /// <param name="options">The phone options.</param>
    /// <param name="photos">Contact photos, matched to senders by name.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="timeProvider">The clock; the system clock when null.</param>
    public PhoneNotificationHub(
        IOptions<PhoneOptions> options,
        IContactPhotoStore photos,
        ILogger<PhoneNotificationHub> logger,
        TimeProvider? timeProvider = null)
    {
        AllowedApps = new HashSet<string>(options.Value.EffectiveAllowedApps, StringComparer.Ordinal);
        ShowCalls = options.Value.ShowCalls;
        Photos = photos;
        Logger = logger;
        Clock = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public bool Show(PhoneNotificationRequest request)
    {
        var isCall = request.CategoryId is PhoneCategories.IncomingCall or PhoneCategories.MissedCall;
        if (isCall ? !ShowCalls : !AllowedApps.Contains(request.AppId))
        {
            Logger.LogDebug("Dropped a phone notification from {AppId}", request.AppId);
            return false;
        }

        if (request.CategoryId == PhoneCategories.IncomingCall)
        {
            Ring(request);
            return true;
        }

        var title = request.Title;
        var body = request.Body;
        var kind = PhoneNotificationKinds.Text;
        var group = GroupOf(request);
        if (request.CategoryId == PhoneCategories.MissedCall)
        {
            (title, var detail) = SplitCall(request.Title, request.Body);
            body = string.IsNullOrWhiteSpace(detail) ? MissedCallText : detail;
            kind = PhoneNotificationKinds.MissedCall;
        }

        var notification = new PhoneNotification(
            request.Id,
            request.AppId,
            request.AppName,
            Truncate(title, MaxTitleLength),
            Truncate(body, MaxBodyLength),
            Clock.GetUtcNow(),
            PhotoUrl(title),
            kind,
            group,
            group is null ? null : PhotoUrl(group));

        // Never log the text itself.
        Logger.LogInformation("Phone notification {Id} from {AppName}", notification.Id, notification.AppName);

        lock (Gate)
        {
            Publish(PhoneEvent.Show(notification));
            if (Remember(notification))
            {
                PublishMissed();
            }
        }

        return true;
    }

    /// <inheritdoc />
    public void Dismiss(uint id)
    {
        lock (Gate)
        {
            if (CurrentCall?.Call.Id == id)
            {
                CurrentCall = null;
                Logger.LogInformation("Phone call {Id} stopped ringing", id);
                Publish(PhoneEvent.CallChanged(null));
            }

            Publish(PhoneEvent.Dismiss(id));
            if (Missed.RemoveAll(m => m.Id == id) > 0)
            {
                PublishMissed();
            }
        }
    }

    /// <inheritdoc />
    public void ClearMissed()
    {
        lock (Gate)
        {
            Missed.Clear();
            PublishMissed();
        }
    }

    /// <inheritdoc />
    public void SetBattery(int? percentage)
    {
        lock (Gate)
        {
            var changed = CurrentBattery() != percentage;
            BatteryPercentage = percentage;
            BatteryHeardAt = Clock.GetUtcNow();
            if (changed)
            {
                Publish(PhoneEvent.Battery(percentage));
            }
        }
    }

    /// <inheritdoc />
    public int? Battery
    {
        get
        {
            lock (Gate)
            {
                return CurrentBattery();
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<MissedText> MissedTexts()
    {
        lock (Gate)
        {
            ForgetExpired();
            return Missed.ToArray();
        }
    }

    /// <inheritdoc />
    public IPhoneEventSubscription Subscribe()
    {
        var subscription = new Subscription(this);
        lock (Gate)
        {
            Subscribers.Add(subscription);
            ForgetExpired();
            subscription.Channel.Writer.TryWrite(PhoneEvent.MissedTexts(Missed.ToArray()));
            if (RingingCall() is { } ringing)
            {
                subscription.Channel.Writer.TryWrite(PhoneEvent.CallChanged(ringing.Call));
            }

            // Even when unknown, so a screen that reconnects drops a level it had before.
            subscription.Channel.Writer.TryWrite(PhoneEvent.Battery(CurrentBattery()));
        }

        return subscription;
    }

    /// <inheritdoc />
    public string? RingingDevice(uint callId)
    {
        lock (Gate)
        {
            return RingingCall() is { } ringing && ringing.Call.Id == callId ? ringing.DeviceHandle : null;
        }
    }

    /// <summary>
    /// Splits a call notification into who is calling and what the phone says about it.
    /// iOS usually titles a call with the caller; when the title is the phone's own label
    /// ("Missed Call", "Incoming Call") the caller is in the body instead.
    /// </summary>
    internal static (string Caller, string Detail) SplitCall(string title, string body)
    {
        var titleIsLabel = title.StartsWith("Missed", StringComparison.OrdinalIgnoreCase)
                           || title.StartsWith("Incoming", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(title) || (titleIsLabel && !string.IsNullOrWhiteSpace(body)))
        {
            return (body, title);
        }

        return (title, body);
    }

    /// <summary>The phone is ringing: every screen shows the call until it stops.</summary>
    private void Ring(PhoneNotificationRequest request)
    {
        var (caller, _) = SplitCall(request.Title, request.Body);
        if (string.IsNullOrWhiteSpace(caller))
        {
            caller = "Unknown caller";
        }

        var call = new PhoneCall(
            request.Id,
            request.AppName,
            Truncate(caller, MaxTitleLength),
            PhotoUrl(caller),
            NullIfBlank(request.PositiveAction),
            NullIfBlank(request.NegativeAction),
            Clock.GetUtcNow());

        // Never log who is calling.
        Logger.LogInformation(
            "Phone call {Id} ringing in {AppName} (answer: {CanAnswer}, decline: {CanDecline})",
            call.Id, call.AppName, call.AnswerLabel is not null, call.DeclineLabel is not null);

        lock (Gate)
        {
            CurrentCall = new Ringing(call, NullIfBlank(request.DeviceHandle));
            Publish(PhoneEvent.CallChanged(call));
        }
    }

    /// <summary>The battery level, unless it hasn't been heard for too long. Call under <see cref="Gate"/>.</summary>
    private int? CurrentBattery() =>
        Clock.GetUtcNow() - BatteryHeardAt > BatteryLifetime ? null : BatteryPercentage;

    /// <summary>The call ringing now, forgetting one that has rung too long. Call under <see cref="Gate"/>.</summary>
    private Ringing? RingingCall()
    {
        if (CurrentCall is { } ringing && Clock.GetUtcNow() - ringing.Call.ReceivedAt > RingLifetime)
        {
            CurrentCall = null;
        }

        return CurrentCall;
    }

    /// <summary>
    /// The group a text was sent to, or null for a one-to-one text. Messages puts a group
    /// chat's name in the subtitle; other apps use the subtitle for other things (an
    /// email's subject), so only Messages' is read as a group.
    /// </summary>
    internal static string? GroupOf(PhoneNotificationRequest request) =>
        request.AppId == PhoneOptions.MessagesAppId && !string.IsNullOrWhiteSpace(request.Subtitle)
            ? Truncate(request.Subtitle.Trim(), MaxTitleLength)
            : null;

    private string? PhotoUrl(string contactName) =>
        Photos.FindPhoto(contactName) is { } photo ? $"/api/phone/contacts/{Uri.EscapeDataString(photo)}" : null;

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// Adds a shown text to the missed list. iOS updates a conversation's notification
    /// as more texts arrive; one that repeats the latest text under its id is the same
    /// text again, not a new one. Call under <see cref="Gate"/>.
    /// </summary>
    /// <returns>Whether the list changed.</returns>
    private bool Remember(PhoneNotification notification)
    {
        var expired = ForgetExpired();
        var latest = Missed.FindLast(m => m.Id == notification.Id);
        if (latest is not null && latest.Body == notification.Body && latest.Title == notification.Title)
        {
            return expired;
        }

        Missed.Add(new MissedText(
            notification.Id,
            notification.Title,
            notification.Body,
            notification.ReceivedAt,
            notification.PhotoUrl,
            notification.Kind,
            notification.Group,
            notification.GroupPhotoUrl));

        if (Missed.Count > MaxMissed)
        {
            Missed.RemoveRange(0, Missed.Count - MaxMissed);
        }

        return true;
    }

    /// <summary>Drops missed texts older than a day. Call under <see cref="Gate"/>.</summary>
    /// <returns>Whether any were dropped.</returns>
    private bool ForgetExpired()
    {
        var cutoff = Clock.GetUtcNow() - MissedLifetime;
        return Missed.RemoveAll(m => m.ReceivedAt < cutoff) > 0;
    }

    /// <summary>Sends every screen the current missed list. Call under <see cref="Gate"/>.</summary>
    private void PublishMissed()
    {
        ForgetExpired();
        Publish(PhoneEvent.MissedTexts(Missed.ToArray()));
    }

    /// <summary>Sends an event to every screen. Call under <see cref="Gate"/>.</summary>
    private void Publish(PhoneEvent phoneEvent)
    {
        foreach (var subscriber in Subscribers)
        {
            subscriber.Channel.Writer.TryWrite(phoneEvent);
        }
    }

    private void Unsubscribe(Subscription subscription)
    {
        lock (Gate)
        {
            Subscribers.Remove(subscription);
        }

        subscription.Channel.Writer.TryComplete();
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : string.Concat(value.AsSpan(0, maxLength - 1), "…");

    /// <summary>The ringing call, with the phone's Bluetooth object for answering it.</summary>
    private sealed record Ringing(PhoneCall Call, string? DeviceHandle);

    private sealed class Subscription : IPhoneEventSubscription
    {
        private readonly PhoneNotificationHub Hub;
        private int Disposed;

        public Subscription(PhoneNotificationHub hub)
        {
            Hub = hub;
        }

        public Channel<PhoneEvent> Channel { get; } = System.Threading.Channels.Channel.CreateBounded<PhoneEvent>(
            new BoundedChannelOptions(SubscriberCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
            });

        public ChannelReader<PhoneEvent> Events => Channel.Reader;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref Disposed, 1) == 0)
            {
                Hub.Unsubscribe(this);
            }
        }
    }
}
