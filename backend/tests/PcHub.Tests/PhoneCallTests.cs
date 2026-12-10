using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PcHub.Core.Configuration;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Phone;
using Xunit;

namespace PcHub.Tests;

/// <summary>
/// Covers calls on the phone: the ringing call every screen shows (from any app, past
/// the app filter), its end, missed calls joining the missed list, and answering or
/// declining through ancs4linux.
/// </summary>
public class PhoneCallTests
{
    private const string Device = "/org/bluez/hci0/dev_00_11_22_33_44_55";

    private sealed class NoPhotos : IContactPhotoStore
    {
        public string? FindPhoto(string contactName) => contactName == "kit ♡" ? "kit.png" : null;

        public (string Path, string ContentType)? Resolve(string fileName) => null;

        public IReadOnlyList<ContactPhoto> List() => [];

        public ContactPhoto Add(string name, byte[] image) => throw new NotSupportedException();

        public bool Rename(string name, string newName) => throw new NotSupportedException();

        public bool Remove(string name) => throw new NotSupportedException();
    }

    private sealed class FakeRunner : ICommandRunner
    {
        public List<string> Calls { get; } = [];
        public CommandResult Result { get; set; } = new(0, "", "");

        public Task<CommandResult> RunAsync(string file, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add($"{file} {string.Join(' ', arguments)}");
            return Task.FromResult(Result);
        }
    }

    private static PhoneNotificationHub CreateHub(TimeProvider? clock = null, bool showCalls = true) =>
        new(
            Options.Create(new PhoneOptions { Enabled = true, ShowCalls = showCalls }),
            new NoPhotos(),
            NullLogger<PhoneNotificationHub>.Instance,
            clock);

    private static PhoneNotificationRequest Ringing(uint id = 40, string title = "kit ♡", string appId = "com.apple.facetime") => new()
    {
        Id = id,
        AppId = appId,
        AppName = "FaceTime",
        Title = title,
        Body = "Incoming Call",
        CategoryId = PhoneCategories.IncomingCall,
        PositiveAction = "Accept",
        NegativeAction = "Decline",
        DeviceHandle = Device,
    };

    private static PhoneNotificationRequest Missed(uint id = 41, string title = "kit ♡", string body = "Missed FaceTime Audio") => new()
    {
        Id = id,
        AppId = "com.apple.facetime",
        AppName = "FaceTime",
        Title = title,
        Body = body,
        CategoryId = PhoneCategories.MissedCall,
    };

    /// <summary>Every event waiting, in order.</summary>
    private static List<PhoneEvent> Drain(IPhoneEventSubscription subscription)
    {
        var events = new List<PhoneEvent>();
        while (subscription.Events.TryRead(out var phoneEvent))
        {
            events.Add(phoneEvent);
        }

        return events;
    }

    [Fact]
    public void AnIncomingCallRingsOnEveryScreenWhateverTheAppFilter()
    {
        var hub = CreateHub();
        using var subscription = hub.Subscribe();
        Drain(subscription);

        Assert.True(hub.Show(Ringing(appId: "net.whatsapp.WhatsApp")));

        var call = Assert.Single(Drain(subscription));
        Assert.Equal("call", call.Type);
        Assert.Equal(40u, call.Call!.Id);
        Assert.Equal("kit ♡", call.Call.Caller);
        Assert.Equal("/api/phone/contacts/kit.png", call.Call.PhotoUrl);
        Assert.Equal("Accept", call.Call.AnswerLabel);
        Assert.Equal("Decline", call.Call.DeclineLabel);
    }

    [Fact]
    public void AnIncomingCallIsNotAPopupOrAMissedText()
    {
        var hub = CreateHub();
        using var subscription = hub.Subscribe();
        Drain(subscription);

        hub.Show(Ringing());

        Assert.DoesNotContain(Drain(subscription), e => e.Type is "show" or "missed");
    }

    [Fact]
    public void TheRingingStopsWhenThePhoneDismissesTheCall()
    {
        var hub = CreateHub();
        hub.Show(Ringing());
        using var subscription = hub.Subscribe();
        Drain(subscription);

        hub.Dismiss(40);

        var stopped = Drain(subscription).First(e => e.Type == "call");
        Assert.Null(stopped.Call);
        Assert.Null(hub.RingingDevice(40));
    }

    [Fact]
    public void AScreenThatConnectsWhileItRingsSeesTheCall()
    {
        var hub = CreateHub();
        hub.Show(Ringing());

        using var subscription = hub.Subscribe();
        var events = Drain(subscription);

        Assert.Equal(["missed", "call", "battery"], events.Select(e => e.Type));
        Assert.Equal(40u, events[1].Call!.Id);
    }

    [Fact]
    public void ACallWhoseEndNeverArrivedIsForgotten()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-08T13:30:00Z"));
        var hub = CreateHub(clock);
        hub.Show(Ringing());
        clock.Advance(PhoneNotificationHub.RingLifetime + TimeSpan.FromSeconds(1));

        using var subscription = hub.Subscribe();

        Assert.DoesNotContain(Drain(subscription), e => e.Type == "call");
        Assert.Null(hub.RingingDevice(40));
    }

    [Fact]
    public void AMissedCallIsAPopupAndJoinsTheMissedList()
    {
        var hub = CreateHub();
        using var subscription = hub.Subscribe();
        Drain(subscription);

        Assert.True(hub.Show(Missed()));

        var events = Drain(subscription);
        var shown = events.Single(e => e.Type == "show").Notification!;
        Assert.Equal(PhoneNotificationKinds.MissedCall, shown.Kind);
        Assert.Equal("kit ♡", shown.Title);
        Assert.Equal("Missed FaceTime Audio", shown.Body);
        var missed = Assert.Single(events.Last(e => e.Type == "missed").Missed!);
        Assert.Equal(PhoneNotificationKinds.MissedCall, missed.Kind);
    }

    [Theory]
    [InlineData("Missed Call", "Alex", "Alex", "Missed Call")]
    [InlineData("Alex", "Missed Call", "Alex", "Missed Call")]
    [InlineData("", "Alex", "Alex", "")]
    [InlineData("Missed Call", "", "Missed Call", "")]
    public void FindsTheCallerInTitleOrBody(string title, string body, string caller, string detail)
    {
        Assert.Equal((caller, detail), PhoneNotificationHub.SplitCall(title, body));
    }

    [Fact]
    public void AMissedCallWithoutWordsSaysMissedCall()
    {
        var hub = CreateHub();
        using var subscription = hub.Subscribe();
        Drain(subscription);

        hub.Show(Missed(body: ""));

        Assert.Equal(PhoneNotificationHub.MissedCallText, Drain(subscription).Single(e => e.Type == "show").Notification!.Body);
    }

    [Fact]
    public void CallsCanBeTurnedOff()
    {
        var hub = CreateHub(showCalls: false);
        using var subscription = hub.Subscribe();
        Drain(subscription);

        Assert.False(hub.Show(Ringing()));
        Assert.False(hub.Show(Missed()));
        Assert.Empty(Drain(subscription));
    }

    [Fact]
    public async Task AnsweringAsksTheObserverForThePositiveAction()
    {
        var hub = CreateHub();
        hub.Show(Ringing());
        var runner = new FakeRunner();
        var control = new PhoneCallControl(hub, runner, isAvailable: true, NullLogger<PhoneCallControl>.Instance);

        Assert.True(await control.RespondAsync(40, answer: true, CancellationToken.None));
        Assert.True(await control.RespondAsync(40, answer: false, CancellationToken.None));

        Assert.Equal(
            [
                $"busctl --system call ancs4linux.Observer / ancs4linux.Observer InvokeDeviceAction sub {Device} 40 true",
                $"busctl --system call ancs4linux.Observer / ancs4linux.Observer InvokeDeviceAction sub {Device} 40 false",
            ],
            runner.Calls);
    }

    [Fact]
    public async Task ACallThatIsNotRingingIsNotActedOn()
    {
        var hub = CreateHub();
        hub.Show(Ringing());
        hub.Dismiss(40);
        var runner = new FakeRunner();
        var control = new PhoneCallControl(hub, runner, isAvailable: true, NullLogger<PhoneCallControl>.Instance);

        Assert.False(await control.RespondAsync(40, answer: false, CancellationToken.None));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task AnOddDevicePathIsRefused()
    {
        var hub = CreateHub();
        var request = Ringing();
        request.DeviceHandle = "/org/bluez/hci0/dev_00 --verbose";
        hub.Show(request);
        var runner = new FakeRunner();
        var control = new PhoneCallControl(hub, runner, isAvailable: true, NullLogger<PhoneCallControl>.Instance);

        await Assert.ThrowsAsync<PhoneCallException>(() => control.RespondAsync(40, answer: true, CancellationToken.None));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task AFailedActionSaysSo()
    {
        var hub = CreateHub();
        hub.Show(Ringing());
        var runner = new FakeRunner { Result = new CommandResult(1, "", "Access denied") };
        var control = new PhoneCallControl(hub, runner, isAvailable: true, NullLogger<PhoneCallControl>.Instance);

        await Assert.ThrowsAsync<PhoneCallException>(() => control.RespondAsync(40, answer: false, CancellationToken.None));
    }
}
