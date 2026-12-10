using PcHubAgent.Local;

namespace PcHubAgent.Tests;

/// <summary>
/// Clip naming mutes the user in Discord while they say a clip's name. The rules that
/// matter: only mute in a call, never unmute someone who muted themselves, and undo
/// exactly once.
/// </summary>
public sealed class SelfMuteHoldTests
{
    [Fact]
    public async Task MutesInACallAndUnmutesAfterwards()
    {
        var discord = new FakeSelfMute { InCall = true, IsMuted = false };
        var hold = new SelfMuteHold(discord);

        Assert.Equal(MuteHoldOutcomes.Muted, await hold.BeginAsync(CancellationToken.None));
        Assert.True(discord.IsMuted);

        Assert.Null(await hold.EndAsync(CancellationToken.None));
        Assert.False(discord.IsMuted);
        Assert.Equal(new[] { true, false }, discord.Sent);
    }

    [Fact]
    public async Task DoesNothingOutsideACall()
    {
        var discord = new FakeSelfMute { InCall = false, IsMuted = false };
        var hold = new SelfMuteHold(discord);

        Assert.Equal(MuteHoldOutcomes.NotInCall, await hold.BeginAsync(CancellationToken.None));
        await hold.EndAsync(CancellationToken.None);

        Assert.Empty(discord.Sent);
    }

    [Fact]
    public async Task LeavesAnAlreadyMutedUserMuted()
    {
        var discord = new FakeSelfMute { InCall = true, IsMuted = true };
        var hold = new SelfMuteHold(discord);

        Assert.Equal(MuteHoldOutcomes.AlreadyMuted, await hold.BeginAsync(CancellationToken.None));
        await hold.EndAsync(CancellationToken.None);

        Assert.Empty(discord.Sent);
        Assert.True(discord.IsMuted);
    }

    [Fact]
    public async Task SendsNothingAtTheEndIfTheUserUnmutedByHand()
    {
        var discord = new FakeSelfMute { InCall = true, IsMuted = false };
        var hold = new SelfMuteHold(discord);
        await hold.BeginAsync(CancellationToken.None);

        discord.IsMuted = false;
        await hold.EndAsync(CancellationToken.None);

        Assert.Equal(new[] { true }, discord.Sent);
    }

    [Fact]
    public async Task EndingTwiceUnmutesOnce()
    {
        var discord = new FakeSelfMute { InCall = true, IsMuted = false };
        var hold = new SelfMuteHold(discord);
        await hold.BeginAsync(CancellationToken.None);

        await hold.EndAsync(CancellationToken.None);
        discord.IsMuted = true; // the user mutes themselves afterwards
        await hold.EndAsync(CancellationToken.None);

        Assert.Equal(new[] { true, false }, discord.Sent);
        Assert.True(discord.IsMuted);
    }

    [Fact]
    public async Task ASecondHoldWhileOneIsActiveIsBusy()
    {
        var discord = new FakeSelfMute { InCall = true, IsMuted = false };
        var hold = new SelfMuteHold(discord);
        await hold.BeginAsync(CancellationToken.None);

        Assert.Equal(MuteHoldOutcomes.Busy, await hold.BeginAsync(CancellationToken.None));
        Assert.Equal(new[] { true }, discord.Sent);
    }

    [Fact]
    public async Task AFailedMuteIsReportedAndNotUndone()
    {
        var discord = new FakeSelfMute { InCall = true, IsMuted = false, FailWith = "Discord is not ready (connecting)." };
        var hold = new SelfMuteHold(discord);

        var outcome = await hold.BeginAsync(CancellationToken.None);
        Assert.StartsWith(MuteHoldOutcomes.Failed + " ", outcome);
        Assert.Contains("not ready", outcome);

        discord.FailWith = null;
        await hold.EndAsync(CancellationToken.None);
        Assert.Equal(new[] { true }, discord.Sent);
    }

    private sealed class FakeSelfMute : ISelfMute
    {
        public bool InCall { get; set; }

        public bool? IsMuted { get; set; }

        public string? FailWith { get; set; }

        public List<bool> Sent { get; } = new();

        public Task<string?> SetMuteAsync(bool mute, CancellationToken cancellationToken)
        {
            Sent.Add(mute);
            if (FailWith != null)
            {
                return Task.FromResult<string?>(FailWith);
            }

            IsMuted = mute;
            return Task.FromResult<string?>(null);
        }
    }
}
