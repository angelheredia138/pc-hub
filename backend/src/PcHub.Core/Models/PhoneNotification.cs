using System.ComponentModel.DataAnnotations;

namespace PcHub.Core.Models;

/// <summary>
/// A notification from the phone, as the bridge on the Pi posts it.
/// </summary>
public sealed class PhoneNotificationRequest
{
    /// <summary>The phone's id for the notification; a later dismissal names it.</summary>
    public uint Id { get; set; }

    /// <summary>The iOS bundle id, e.g. <c>com.apple.MobileSMS</c>.</summary>
    [Required]
    public string AppId { get; set; } = string.Empty;

    /// <summary>The app's display name, e.g. "Messages".</summary>
    public string AppName { get; set; } = string.Empty;

    /// <summary>For a text, who sent it.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>For a text, what it says.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>
    /// The notification's subtitle. For a group text in Messages, the group's name; empty
    /// for a one-to-one text.
    /// </summary>
    public string Subtitle { get; set; } = string.Empty;

    /// <summary>
    /// The ANCS category: <see cref="PhoneCategories.IncomingCall"/>,
    /// <see cref="PhoneCategories.MissedCall"/>, or another (0 when unknown).
    /// </summary>
    public int CategoryId { get; set; }

    /// <summary>The phone's label for the positive action, such as "Accept" on a call; null when none.</summary>
    public string? PositiveAction { get; set; }

    /// <summary>The phone's label for the negative action, such as "Decline" on a call; null when none.</summary>
    public string? NegativeAction { get; set; }

    /// <summary>The phone's Bluetooth object path, which an action must name.</summary>
    public string? DeviceHandle { get; set; }
}

/// <summary>
/// The phone's battery level, as the bridge on the Pi posts it.
/// </summary>
public sealed class PhoneBatteryRequest
{
    /// <summary>The level in percent; null when no phone is connected or it reports none.</summary>
    [Range(0, 100)]
    public int? Percentage { get; set; }
}

/// <summary>
/// The ANCS notification categories the hub treats specially. Every app that rings
/// through iOS's call screen (Phone, FaceTime, WhatsApp...) uses the call categories.
/// </summary>
public static class PhoneCategories
{
    /// <summary>The phone is ringing.</summary>
    public const int IncomingCall = 1;

    /// <summary>A call that rang out unanswered.</summary>
    public const int MissedCall = 2;
}

/// <summary>What a notification or missed item is, for the browser.</summary>
public static class PhoneNotificationKinds
{
    /// <summary>A text (or another allowed app's notification).</summary>
    public const string Text = "text";

    /// <summary>A call that rang out unanswered.</summary>
    public const string MissedCall = "missedCall";
}

/// <summary>
/// A notification as the browser receives it.
/// </summary>
/// <param name="Id">The phone's id for the notification.</param>
/// <param name="AppId">The iOS bundle id.</param>
/// <param name="AppName">The app's display name.</param>
/// <param name="Title">For a text, who sent it.</param>
/// <param name="Body">For a text, what it says.</param>
/// <param name="ReceivedAt">When the Pi received it.</param>
/// <param name="PhotoUrl">The sender's contact photo on the Pi, or null to draw initials.</param>
/// <param name="Kind">A <see cref="PhoneNotificationKinds"/> value.</param>
/// <param name="Group">For a group text, the group's name; null for a one-to-one text.</param>
/// <param name="GroupPhotoUrl">The group's photo on the Pi, or null to draw its initials.</param>
public sealed record PhoneNotification(
    uint Id,
    string AppId,
    string AppName,
    string Title,
    string Body,
    DateTimeOffset ReceivedAt,
    string? PhotoUrl = null,
    string Kind = PhoneNotificationKinds.Text,
    string? Group = null,
    string? GroupPhotoUrl = null);

/// <summary>
/// One text (or missed call) the Pi showed that is still unread on the phone.
/// </summary>
/// <param name="Id">The phone's id for its notification. iOS gives each text its own; an
/// updated notification may repeat one.</param>
/// <param name="Title">Who sent it.</param>
/// <param name="Body">What it says.</param>
/// <param name="ReceivedAt">When the Pi received it.</param>
/// <param name="PhotoUrl">The sender's contact photo on the Pi, or null to draw initials.</param>
/// <param name="Kind">A <see cref="PhoneNotificationKinds"/> value.</param>
/// <param name="Group">For a group text, the group's name; null for a one-to-one text.</param>
/// <param name="GroupPhotoUrl">The group's photo on the Pi, or null to draw its initials.</param>
public sealed record MissedText(
    uint Id,
    string Title,
    string Body,
    DateTimeOffset ReceivedAt,
    string? PhotoUrl = null,
    string Kind = PhoneNotificationKinds.Text,
    string? Group = null,
    string? GroupPhotoUrl = null);

/// <summary>
/// The phone ringing, as the browser receives it.
/// </summary>
/// <param name="Id">The phone's id for the call's notification.</param>
/// <param name="AppName">Which app is ringing: "Phone", "FaceTime", "WhatsApp"...</param>
/// <param name="Caller">Who is calling, as the phone names them.</param>
/// <param name="PhotoUrl">The caller's contact photo on the Pi, or null to draw initials.</param>
/// <param name="AnswerLabel">The phone's label for answering ("Accept"), or null when it offers none.</param>
/// <param name="DeclineLabel">The phone's label for declining ("Decline"), or null when it offers none.</param>
/// <param name="ReceivedAt">When it started ringing.</param>
public sealed record PhoneCall(
    uint Id,
    string AppName,
    string Caller,
    string? PhotoUrl,
    string? AnswerLabel,
    string? DeclineLabel,
    DateTimeOffset ReceivedAt);

/// <summary>
/// One message on the browser's phone event stream: a notification to show, the id of
/// one the phone has dismissed (read or cleared on the phone itself), or the texts still
/// unread on the phone, the call ringing now, or the phone's battery level.
/// </summary>
/// <param name="Type">"show", "dismiss", "missed", "call" or "battery".</param>
/// <param name="Notification">The notification, for "show".</param>
/// <param name="Id">The notification's id, for "show" and "dismiss".</param>
/// <param name="Missed">Every text still unread on the phone, oldest first, for "missed".</param>
/// <param name="Call">For "call": the call ringing now, or null once it stops.</param>
/// <param name="Percentage">For "battery": the phone's level in percent, or null when unknown.</param>
public sealed record PhoneEvent(
    string Type,
    PhoneNotification? Notification,
    uint? Id,
    IReadOnlyList<MissedText>? Missed = null,
    PhoneCall? Call = null,
    int? Percentage = null)
{
    /// <summary>A notification to show.</summary>
    public static PhoneEvent Show(PhoneNotification notification) => new("show", notification, notification.Id);

    /// <summary>A notification the phone dismissed.</summary>
    public static PhoneEvent Dismiss(uint id) => new("dismiss", null, id);

    /// <summary>The texts still unread on the phone, replacing any earlier list.</summary>
    public static PhoneEvent MissedTexts(IReadOnlyList<MissedText> missed) => new("missed", null, null, missed);

    /// <summary>The phone started ringing, or (null) stopped.</summary>
    public static PhoneEvent CallChanged(PhoneCall? call) => new("call", null, call?.Id, null, call);

    /// <summary>The phone's battery level changed, or (null) is no longer known.</summary>
    public static PhoneEvent Battery(int? percentage) => new("battery", null, null, Percentage: percentage);
}
