using PcHub.Core.Models;
using PcHub.Infrastructure.Discord;
using PcHub.Infrastructure.Phone;
using Xunit;

namespace PcHub.Tests;

/// <summary>
/// Which phone events make a sound on the PC.
/// </summary>
public class PhoneSoundTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    private readonly PhoneSoundDecider Decider = new();

    private static PhoneEvent Text(uint id, string body, string kind = PhoneNotificationKinds.Text) =>
        PhoneEvent.Show(new PhoneNotification(id, "com.apple.MobileSMS", "Messages", "Someone", body, Now, null, kind));

    private static PhoneEvent Ringing(uint id) =>
        PhoneEvent.CallChanged(new PhoneCall(id, "Phone", "Someone", null, "Accept", "Decline", Now));

    [Fact]
    public void ATextDings()
    {
        Assert.Equal(SoundNames.Text, Decider.SoundFor(Text(1, "hey")));
    }

    [Fact]
    public void TheSameTextAgainIsSilent()
    {
        Decider.SoundFor(Text(1, "hey"));

        Assert.Null(Decider.SoundFor(Text(1, "hey")));
    }

    [Fact]
    public void ANewTextInTheSameConversationDings()
    {
        Decider.SoundFor(Text(1, "hey"));

        Assert.Equal(SoundNames.Text, Decider.SoundFor(Text(1, "you there?")));
    }

    [Fact]
    public void AMissedCallDoesNotDing()
    {
        Assert.Null(Decider.SoundFor(Text(2, "Missed call", PhoneNotificationKinds.MissedCall)));
    }

    [Fact]
    public void ACallRingsUntilItStops()
    {
        Assert.Equal(SoundNames.Ring, Decider.SoundFor(Ringing(7)));
        Assert.Null(Decider.SoundFor(Ringing(7)));
        Assert.Equal(PhoneSoundDecider.Stop, Decider.SoundFor(PhoneEvent.CallChanged(null)));
    }

    [Fact]
    public void NoCallEndingWithoutARingIsSilent()
    {
        Assert.Null(Decider.SoundFor(PhoneEvent.CallChanged(null)));
    }

    [Fact]
    public void DismissalsAndTheMissedListAreSilent()
    {
        Assert.Null(Decider.SoundFor(PhoneEvent.Dismiss(1)));
        Assert.Null(Decider.SoundFor(PhoneEvent.MissedTexts(Array.Empty<MissedText>())));
    }
}
