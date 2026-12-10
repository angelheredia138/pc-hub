using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PcHub.Core.Configuration;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Phone;
using Xunit;

namespace PcHub.Tests;

/// <summary>
/// Covers the phone notification fan-out: the app filter, trimming, delivery to every
/// open screen, never replaying popups to a screen that connects later, and the list of
/// texts still unread on the phone.
/// </summary>
public class PhoneNotificationHubTests
{
    /// <summary>A photo store that knows one contact.</summary>
    private sealed class OnePhotoStore : IContactPhotoStore
    {
        public string? FindPhoto(string contactName) => contactName == "kit ♡" ? "kit.png" : null;

        public (string Path, string ContentType)? Resolve(string fileName) => null;

        public IReadOnlyList<ContactPhoto> List() => [new ContactPhoto { Name = "kit ♡", FileName = "kit.png" }];

        public ContactPhoto Add(string name, byte[] image) => throw new NotSupportedException();

        public bool Rename(string name, string newName) => throw new NotSupportedException();

        public bool Remove(string name) => throw new NotSupportedException();
    }

    private static PhoneNotificationHub CreateHub(params string[] allowedApps) =>
        CreateHub(TimeProvider.System, allowedApps);

    private static PhoneNotificationHub CreateHub(TimeProvider clock, params string[] allowedApps) =>
        new(
            Options.Create(new PhoneOptions { Enabled = true, AllowedApps = allowedApps }),
            new OnePhotoStore(),
            NullLogger<PhoneNotificationHub>.Instance,
            clock);

    private static PhoneNotificationRequest Text(uint id = 7, string body = "See you soon!", string title = "Alex") => new()
    {
        Id = id,
        AppId = PhoneOptions.MessagesAppId,
        AppName = "Messages",
        Title = title,
        Body = body,
    };

    /// <summary>
    /// Subscribes and takes the missed list and battery level every new screen gets first
    /// (with no call ringing).
    /// </summary>
    private static IPhoneEventSubscription Subscribe(PhoneNotificationHub hub)
    {
        var subscription = hub.Subscribe();
        Assert.True(subscription.Events.TryRead(out var first));
        Assert.Equal("missed", first!.Type);
        Assert.True(subscription.Events.TryRead(out var second));
        Assert.Equal("battery", second!.Type);
        return subscription;
    }

    /// <summary>The next event of this type, skipping others; null when there is none.</summary>
    private static PhoneEvent? Next(IPhoneEventSubscription subscription, string type)
    {
        while (subscription.Events.TryRead(out var phoneEvent))
        {
            if (phoneEvent.Type == type)
            {
                return phoneEvent;
            }
        }

        return null;
    }

    /// <summary>The latest missed list sent, after draining everything waiting.</summary>
    private static IReadOnlyList<MissedText>? LatestMissed(IPhoneEventSubscription subscription)
    {
        IReadOnlyList<MissedText>? latest = null;
        while (subscription.Events.TryRead(out var phoneEvent))
        {
            if (phoneEvent.Type == "missed")
            {
                latest = phoneEvent.Missed;
            }
        }

        return latest;
    }

    [Fact]
    public void ShowsMessagesByDefault()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        Assert.True(hub.Show(Text()));

        Assert.True(subscription.Events.TryRead(out var phoneEvent));
        Assert.Equal("show", phoneEvent!.Type);
        Assert.Equal(7u, phoneEvent.Id);
        Assert.Equal("Alex", phoneEvent.Notification!.Title);
        Assert.Equal("See you soon!", phoneEvent.Notification.Body);
    }

    [Fact]
    public void DropsAppsThatAreNotAllowed()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        var shown = hub.Show(new PhoneNotificationRequest { Id = 1, AppId = "com.burbn.instagram", Title = "x" });

        Assert.False(shown);
        Assert.False(subscription.Events.TryRead(out _));
    }

    [Fact]
    public void ConfiguredAppsReplaceTheMessagesDefault()
    {
        var hub = CreateHub("com.apple.mobilephone");
        using var subscription = Subscribe(hub);

        Assert.False(hub.Show(Text()));
        Assert.True(hub.Show(new PhoneNotificationRequest { Id = 2, AppId = "com.apple.mobilephone", Title = "Missed call" }));
        Assert.True(subscription.Events.TryRead(out _));
    }

    [Fact]
    public void TrimsVeryLongTexts()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        hub.Show(Text(body: new string('a', 2_000)));

        Assert.True(subscription.Events.TryRead(out var phoneEvent));
        var body = phoneEvent!.Notification!.Body;
        Assert.Equal(PhoneNotificationHub.MaxBodyLength, body.Length);
        Assert.EndsWith("…", body);
    }

    [Fact]
    public void ReachesEveryOpenScreen()
    {
        var hub = CreateHub();
        using var first = Subscribe(hub);
        using var second = Subscribe(hub);

        hub.Show(Text());

        Assert.True(first.Events.TryRead(out _));
        Assert.True(second.Events.TryRead(out _));
    }

    [Fact]
    public void RelaysDismissals()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        hub.Dismiss(7);

        Assert.True(subscription.Events.TryRead(out var phoneEvent));
        Assert.Equal("dismiss", phoneEvent!.Type);
        Assert.Equal(7u, phoneEvent.Id);
        Assert.Null(phoneEvent.Notification);
    }

    [Fact]
    public void DoesNotReplayPopupsToALaterScreen()
    {
        var hub = CreateHub();
        hub.Show(Text());

        using var late = hub.Subscribe();

        Assert.True(late.Events.TryRead(out var first));
        Assert.Equal("missed", first!.Type);
        Assert.Single(first.Missed!);
        Assert.True(late.Events.TryRead(out var second));
        Assert.Equal("battery", second!.Type);
        Assert.False(late.Events.TryRead(out _));
    }

    [Fact]
    public void StopsDeliveringOnceDisposed()
    {
        var hub = CreateHub();
        var subscription = Subscribe(hub);
        subscription.Dispose();

        hub.Show(Text());

        Assert.False(subscription.Events.TryRead(out _));
        Assert.True(subscription.Events.Completion.IsCompleted);
    }

    [Fact]
    public void LinksTheSendersPhotoWhenThereIsOne()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        hub.Show(new PhoneNotificationRequest { Id = 3, AppId = PhoneOptions.MessagesAppId, Title = "kit ♡", Body = "hi" });
        hub.Show(Text());

        Assert.Equal("/api/phone/contacts/kit.png", Next(subscription, "show")!.Notification!.PhotoUrl);
        Assert.Null(Next(subscription, "show")!.Notification!.PhotoUrl);
    }

    [Fact]
    public void AGroupTextNamesItsGroup()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        var request = Text(title: "Alex");
        request.Subtitle = "  The Crew ";
        hub.Show(request);

        var notification = Next(subscription, "show")!.Notification!;
        Assert.Equal("Alex", notification.Title);
        Assert.Equal("The Crew", notification.Group);
        Assert.Equal("The Crew", LatestMissed(subscription)!.Single().Group);
    }

    [Fact]
    public void AOneToOneTextHasNoGroup()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        hub.Show(Text());

        var notification = Next(subscription, "show")!.Notification!;
        Assert.Null(notification.Group);
        Assert.Null(notification.GroupPhotoUrl);
    }

    [Fact]
    public void OnlyMessagesSubtitlesAreGroups()
    {
        var hub = CreateHub("com.google.Gmail");
        using var subscription = Subscribe(hub);

        hub.Show(new PhoneNotificationRequest
        {
            Id = 4, AppId = "com.google.Gmail", Title = "Alex", Subtitle = "Invoice", Body = "Attached.",
        });

        Assert.Null(Next(subscription, "show")!.Notification!.Group);
    }

    [Fact]
    public void LinksTheGroupsPhotoWhenThereIsOne()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        var request = Text(title: "Alex");
        request.Subtitle = "kit ♡";
        hub.Show(request);

        var notification = Next(subscription, "show")!.Notification!;
        Assert.Null(notification.PhotoUrl);
        Assert.Equal("/api/phone/contacts/kit.png", notification.GroupPhotoUrl);
    }

    [Fact]
    public void ANewScreenStartsWithNoMissedTexts()
    {
        var hub = CreateHub();
        using var subscription = hub.Subscribe();

        Assert.True(subscription.Events.TryRead(out var first));
        Assert.Equal("missed", first!.Type);
        Assert.Empty(first.Missed!);
    }

    [Fact]
    public void EachShownTextIsMissedUntilReadOnThePhone()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        hub.Show(Text(id: 1, body: "first"));
        hub.Show(Text(id: 2, body: "other", title: "kit ♡"));

        var missed = LatestMissed(subscription)!;
        Assert.Equal(new[] { "first", "other" }, missed.Select(m => m.Body));
        Assert.Equal("Alex", missed[0].Title);
        Assert.Equal("/api/phone/contacts/kit.png", missed[1].PhotoUrl);
    }

    [Fact]
    public void ConversationUpdatesCountAsMoreTexts()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        hub.Show(Text(id: 1, body: "one"));
        hub.Show(Text(id: 1, body: "two"));
        hub.Show(Text(id: 1, body: "three"));

        Assert.Equal(new[] { "one", "two", "three" }, LatestMissed(subscription)!.Select(m => m.Body));
    }

    [Fact]
    public void TheSameTextAgainIsNotCountedTwice()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        hub.Show(Text(id: 1, body: "hi"));
        Assert.Single(LatestMissed(subscription)!);

        hub.Show(Text(id: 1, body: "hi"));

        Assert.NotNull(Next(subscription, "show"));
        Assert.Null(LatestMissed(subscription));
    }

    [Fact]
    public void ReadingAConversationOnThePhoneClearsAllItsTexts()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);
        hub.Show(Text(id: 1, body: "one"));
        hub.Show(Text(id: 1, body: "two"));
        hub.Show(Text(id: 2, body: "other"));
        LatestMissed(subscription);

        hub.Dismiss(1);

        Assert.Equal(new[] { "other" }, LatestMissed(subscription)!.Select(m => m.Body));
    }

    [Fact]
    public void DismissingSomethingNotMissedSendsNoNewList()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        hub.Dismiss(9);

        Assert.Equal("dismiss", Next(subscription, "dismiss")!.Type);
        Assert.Null(LatestMissed(subscription));
    }

    [Fact]
    public void ClearEmptiesTheListForEveryScreen()
    {
        var hub = CreateHub();
        using var first = Subscribe(hub);
        using var second = Subscribe(hub);
        hub.Show(Text());

        hub.ClearMissed();

        Assert.Empty(LatestMissed(first)!);
        Assert.Empty(LatestMissed(second)!);
    }

    [Fact]
    public void FiltersOutAppsThatAreNotAllowedFromTheMissedList()
    {
        var hub = CreateHub();
        using var subscription = Subscribe(hub);

        hub.Show(new PhoneNotificationRequest { Id = 1, AppId = "com.burbn.instagram", Title = "x" });

        Assert.Null(LatestMissed(subscription));
    }

    [Fact]
    public void KeepsOnlyTheNewestFifty()
    {
        var hub = CreateHub();
        for (uint i = 0; i < PhoneNotificationHub.MaxMissed + 5; i++)
        {
            hub.Show(Text(id: i, body: $"text {i}"));
        }

        using var subscription = hub.Subscribe();
        Assert.True(subscription.Events.TryRead(out var first));
        Assert.Equal(PhoneNotificationHub.MaxMissed, first!.Missed!.Count);
        Assert.Equal("text 5", first.Missed[0].Body);
    }

    [Fact]
    public void ForgetsTextsAfterADay()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-05T08:00:00Z"));
        var hub = CreateHub(clock);
        hub.Show(Text(id: 1, body: "old"));
        clock.Advance(TimeSpan.FromHours(20));
        hub.Show(Text(id: 2, body: "newer"));
        clock.Advance(TimeSpan.FromHours(5));

        using var subscription = hub.Subscribe();

        Assert.True(subscription.Events.TryRead(out var first));
        Assert.Equal(new[] { "newer" }, first!.Missed!.Select(m => m.Body));
    }

    [Fact]
    public void SendsTheBatteryOnlyWhenItChanges()
    {
        var hub = CreateHub();
        using var subscription = hub.Subscribe();
        Assert.Null(Next(subscription, "battery")!.Percentage);

        hub.SetBattery(80);
        hub.SetBattery(80);
        hub.SetBattery(79);
        hub.SetBattery(null);

        Assert.Equal(80, Next(subscription, "battery")!.Percentage);
        Assert.Equal(79, Next(subscription, "battery")!.Percentage);
        var unknown = Next(subscription, "battery");
        Assert.NotNull(unknown);
        Assert.Null(unknown.Percentage);
        Assert.Null(Next(subscription, "battery"));
    }

    [Fact]
    public void ANewScreenGetsTheBatteryLevel()
    {
        var hub = CreateHub();
        hub.SetBattery(42);

        using var subscription = hub.Subscribe();

        Assert.Equal(42, Next(subscription, "battery")!.Percentage);
    }

    [Fact]
    public void ForgetsABatteryLevelNotHeardForMinutes()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-09T08:00:00Z"));
        var hub = CreateHub(clock);
        hub.SetBattery(42);
        clock.Advance(PhoneNotificationHub.BatteryLifetime + TimeSpan.FromSeconds(1));

        using var subscription = hub.Subscribe();

        var battery = Next(subscription, "battery");
        Assert.NotNull(battery);
        Assert.Null(battery.Percentage);
    }
}
