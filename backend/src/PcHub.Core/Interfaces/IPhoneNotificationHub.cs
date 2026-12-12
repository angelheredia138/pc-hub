using System.Threading.Channels;
using PcHub.Core.Models;

namespace PcHub.Core.Interfaces;

/// <summary>
/// Fans phone notifications out to every open screen, and remembers the texts still
/// unread on the phone (the missed-texts badge).
/// <para>
/// Popups are never replayed: a screen that connects later sees only what arrives after
/// it, so a reload never brings back popups that were already shown. It does get the
/// missed texts at once, as its first event.
/// </para>
/// <para>
/// The missed texts live in memory only: a restart of the backend forgets them, and texts
/// that arrived while the Pi was off or disconnected from the phone never appear.
/// </para>
/// </summary>
public interface IPhoneNotificationHub
{
    /// <summary>
    /// Shows a notification, if it comes from an allowed app or is a call. An incoming
    /// call becomes the ringing call (until the phone dismisses it); a missed call is
    /// shown and remembered like a text.
    /// </summary>
    /// <returns>Whether it was shown (false when its app is filtered out).</returns>
    bool Show(PhoneNotificationRequest request);

    /// <summary>
    /// Tells every screen the phone dismissed a notification, and drops its texts from the
    /// missed list (it was read or cleared on the phone). For the ringing call, it means
    /// the ringing stopped: answered, declined, or the caller gave up.
    /// </summary>
    void Dismiss(uint id);

    /// <summary>
    /// Empties the missed list on the Pi. The texts stay unread on the phone; there is no
    /// way to mark them read from here.
    /// </summary>
    void ClearMissed();

    /// <summary>
    /// The phone's Bluetooth object for the call ringing now, so an answer or decline can
    /// be sent to it; null when that call isn't ringing (any more).
    /// </summary>
    /// <param name="callId">The call's notification id.</param>
    string? RingingDevice(uint callId);

    /// <summary>
    /// Records the phone's battery level and tells every screen when it changed. The
    /// bridge re-sends it every minute; a level not heard again for a few minutes is
    /// treated as unknown.
    /// </summary>
    /// <param name="percentage">The level in percent; null when no phone is connected.</param>
    void SetBattery(int? percentage);

    /// <summary>The phone's battery level, or null when unknown or not heard lately.</summary>
    int? Battery { get; }

    /// <summary>The texts the hub showed that are still unread on the phone (last 24 h), oldest first.</summary>
    /// <returns>A copy of the list.</returns>
    IReadOnlyList<MissedText> MissedTexts();

    /// <summary>
    /// Starts receiving events, beginning with the current missed texts, then the call
    /// ringing now if there is one, then the battery level (null when unknown). Dispose
    /// the subscription to stop.
    /// </summary>
    IPhoneEventSubscription Subscribe();
}

/// <summary>
/// A live feed of phone events for one screen.
/// </summary>
public interface IPhoneEventSubscription : IDisposable
{
    /// <summary>The events, in order.</summary>
    ChannelReader<PhoneEvent> Events { get; }
}
