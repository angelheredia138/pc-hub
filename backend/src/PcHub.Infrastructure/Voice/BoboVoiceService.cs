using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Discord;

namespace PcHub.Infrastructure.Voice;

/// <summary>
/// The Pi's half of talking to Bobo:
/// <list type="bullet">
/// <item>Shows each moment on the screens (listening, thinking, his answer) through the PC
/// state, and clears it a few seconds after the answer.</item>
/// <item>Runs each command heard (<see cref="VoiceCommandRunner"/>), one at a time.</item>
/// <item>Answers a wake that came to nothing with "Didn't catch that", so a miss is never
/// silent.</item>
/// <item>Asks "Are you sure?" before locking, restarting or shutting down, and does it
/// only on a clear yes, heard without his name.</item>
/// <item>Keeps each one in the <see cref="VoiceHistory"/>.</item>
/// <item>Keeps the PC's listening matching Settings › Listen for "Bobo".</item>
/// </list>
/// </summary>
public sealed class BoboVoiceService : BackgroundService
{
    /// <summary>How long an answer stays up.</summary>
    public static readonly TimeSpan ReplyFor = TimeSpan.FromSeconds(8);

    /// <summary>How long "Didn't catch that" stays up.</summary>
    public static readonly TimeSpan MissedFor = TimeSpan.FromSeconds(4);

    /// <summary>
    /// How long a spoken answer, a problem or "didn't catch that" stays (his face, and the
    /// caption when there is one) once he talks: he said it, so it needn't linger.
    /// </summary>
    public static readonly TimeSpan SaidFor = TimeSpan.FromSeconds(3.5);

    /// <summary>What Bobo says when a wake came to nothing.</summary>
    public const string MissedReply = "Didn't catch that";

    /// <summary>How long a moment may sit in listening or thinking before it's dropped (the agent went away).</summary>
    public static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(20);

    /// <summary>How long Bobo waits for "yes" or "no" after asking.</summary>
    public static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(12);

    // Cheap (a comparison; a command only when they differ), so turning listening back on
    // in Settings takes effect within a second.
    private static readonly TimeSpan SyncEvery = TimeSpan.FromSeconds(1);

    private readonly AgentStateStore Store;
    private readonly IServiceScopeFactory Scopes;
    private readonly IHubSettingsStore Settings;
    private readonly IPcService Pc;
    private readonly VoiceHistory History;
    private readonly TimeProvider Clock;
    private readonly ILogger<BoboVoiceService> Logger;
    // The question waiting for its answer; only touched on the inbox's one reader.
    private PendingQuestion? Asked;
    private readonly Channel<BoboVoiceEvent> Inbox = Channel.CreateBounded<BoboVoiceEvent>(
        new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    /// <summary>
    /// Initializes a new instance of the <see cref="BoboVoiceService"/> class.
    /// </summary>
    /// <param name="store">Where moments are shown and voice events come from.</param>
    /// <param name="scopes">For a <see cref="VoiceCommandRunner"/> per command.</param>
    /// <param name="settings">For Listen for "Bobo".</param>
    /// <param name="pc">To turn the PC's listening on or off.</param>
    /// <param name="history">Where each command and answer is kept.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="clock">The clock. Defaults to the system clock.</param>
    public BoboVoiceService(
        AgentStateStore store,
        IServiceScopeFactory scopes,
        IHubSettingsStore settings,
        IPcService pc,
        VoiceHistory history,
        ILogger<BoboVoiceService> logger,
        TimeProvider? clock = null)
    {
        Store = store;
        Scopes = scopes;
        Settings = settings;
        Pc = pc;
        History = history;
        Clock = clock ?? TimeProvider.System;
        Logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Store.BoboVoiceReceived += OnVoice;
        try
        {
            var sync = SyncLoopAsync(stoppingToken);
            await foreach (var voice in Inbox.Reader.ReadAllAsync(stoppingToken))
            {
                await HandleAsync(voice, stoppingToken);
            }

            await sync;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
        finally
        {
            Store.BoboVoiceReceived -= OnVoice;
        }
    }

    private void OnVoice(BoboVoiceEvent voice) => Inbox.Writer.TryWrite(voice);

    private async Task HandleAsync(BoboVoiceEvent voice, CancellationToken cancellationToken)
    {
        // A question waits for its answer for a while; after that, or once a new wake starts
        // something else, it's dropped (and nothing is done).
        var asked = Asked is { } pending && Clock.GetUtcNow() < pending.Until ? pending : null;
        var isAnswer = asked != null && voice.Id == asked.Id;

        switch (voice.Phase)
        {
            case BoboPhases.Listening:
            case BoboPhases.Thinking:
                Show(new PcBoboMoment
                {
                    Id = voice.Id,
                    Phase = voice.Phase == BoboPhases.Listening ? PcBoboPhases.Listening : PcBoboPhases.Thinking,
                    // While he waits for the answer, the question stays up.
                    Reply = isAnswer ? asked!.Question : null,
                    At = Clock.GetUtcNow()
                }, StuckAfter);
                return;

            case BoboPhases.Missed:
                if (isAnswer)
                {
                    Asked = null;
                    Answer(voice.Id, null, new VoiceReply("No answer, so I won't", Ok: false) { Intent = "Confirm { no answer }" });
                    return;
                }

                // Only over his own moment: a newer wake's listening face stays.
                if (Store.BoboMomentId is { } showing && showing != voice.Id)
                {
                    return;
                }

                var missed = new PcBoboMoment
                {
                    Id = voice.Id,
                    Phase = PcBoboPhases.Reply,
                    Heard = string.IsNullOrWhiteSpace(voice.Text) ? null : voice.Text.Trim(),
                    Reply = MissedReply,
                    IsOk = false,
                    At = Clock.GetUtcNow()
                };
                Show(missed, Settings.Get().BoboTalks ? SaidFor : MissedFor);
                if (Settings.Get().BoboTalks)
                {
                    Speak(missed);
                }

                History.Add(new VoiceHistoryEntry(Clock.GetUtcNow(), voice.Text, "Missed", MissedReply, false));
                return;

            case BoboPhases.Heard:
                Show(new PcBoboMoment
                {
                    Id = voice.Id,
                    Phase = PcBoboPhases.Thinking,
                    Heard = voice.Text,
                    At = Clock.GetUtcNow()
                }, StuckAfter);

                // The answer to his question: its own listen, or "Bobo, yes" said instead
                // (when the PC couldn't listen without the name).
                var answersIt = asked != null && (isAnswer || VoiceIntentParser.ReadAnswer(voice.Text) != null);
                Asked = null;
                var reply = await RunAsync(
                    runner => answersIt ? runner.ConfirmAsync(asked!.Action, voice.Text, cancellationToken) : runner.RunAsync(voice.Text, cancellationToken),
                    cancellationToken);
                Answer(voice.Id, voice.Text, reply);
                if (reply.Confirm is { } action)
                {
                    await AskAsync(action, reply.Text, cancellationToken);
                }

                return;
        }
    }

    /// <summary>Runs something on a fresh <see cref="VoiceCommandRunner"/>, giving up after 15 s.</summary>
    private async Task<VoiceReply> RunAsync(Func<VoiceCommandRunner, Task<VoiceReply>> work, CancellationToken cancellationToken)
    {
        using var scope = Scopes.CreateScope();
        var runner = scope.ServiceProvider.GetRequiredService<VoiceCommandRunner>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            return await work(runner);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new VoiceReply("That took too long.", Ok: false);
        }
    }

    /// <summary>Shows his answer (or clears the moment for "never mind") and keeps it in the history.</summary>
    private void Answer(string id, string? heard, VoiceReply reply)
    {
        Logger.LogInformation("Bobo answered ({Ok})", reply.Cancelled ? "cancelled" : reply.Ok ? "ok" : "not ok");
        History.Add(new VoiceHistoryEntry(Clock.GetUtcNow(), heard, reply.Intent ?? "?", reply.Text, reply.Ok));
        if (reply.Cancelled)
        {
            // "Never mind": his face goes back to normal at once, unless a newer wake took over.
            if (Store.BoboMomentId == id)
            {
                Store.SetBoboMoment(null);
            }

            return;
        }

        // Once he talks: questions he answers and problems are said, not shown; things he
        // just did are neither; "didn't catch that", "are you sure?" and texts still show.
        var talks = Settings.Get().BoboTalks;
        var says = talks && reply.Kind != ReplyKind.Done && !string.IsNullOrWhiteSpace(reply.Text);
        var moment = new PcBoboMoment
        {
            Id = id,
            Phase = PcBoboPhases.Reply,
            Heard = heard,
            Reply = reply.Text,
            IsOk = reply.Ok,
            Texts = reply.Texts,
            Navigate = reply.Navigate,
            Caption = !talks || reply.Kind is ReplyKind.NotUnderstood or ReplyKind.Question || reply.Texts is { Count: > 0 },
            At = Clock.GetUtcNow()
        };
        if (says)
        {
            Speak(moment);
        }

        Show(moment, reply.Navigate != null ? MissedFor : reply.Confirm != null ? AnswerWithin : reply.Texts is { Count: > 0 } ? ReplyFor * 2 : talks ? SaidFor : ReplyFor);
    }

    /// <summary>
    /// Waits for the answer to "Shut down the PC?": the PC listens once without his name,
    /// and the answer comes back under a new id. If the PC can't, "Bobo, yes" works too.
    /// </summary>
    private async Task AskAsync(ConfirmAction action, string question, CancellationToken cancellationToken)
    {
        var id = "ask-" + Guid.NewGuid().ToString("N")[..8];
        Asked = new PendingQuestion(id, action, question, Clock.GetUtcNow() + AnswerWithin);
        try
        {
            await Pc.ListenForAnswerAsync(id, cancellationToken);
        }
        catch (PcHub.Core.Exceptions.PcCommandException ex)
        {
            Logger.LogInformation("The PC can't listen for the answer ({Message}); \"Bobo, yes\" still works", ex.Message);
        }
    }

    /// <summary>Shows a moment, and clears it after <paramref name="lifetime"/> unless a newer one replaced it.</summary>
/// <summary>
    /// Says the moment's reply on the PC. If he can't (old agent, no voice installed, PC
    /// off), the caption shows instead, so an answer is never lost.
    /// </summary>
    private void Speak(PcBoboMoment moment) =>
        _ = Task.Run(async () =>
        {
            try
            {
                await Pc.SayAsync(moment.Id, moment.Reply!, CancellationToken.None);
            }
            catch (Exception ex) when (ex is PcHub.Core.Exceptions.PcCommandException or InvalidOperationException or ArgumentException or TimeoutException)
            {
                Logger.LogInformation("Bobo couldn't speak ({Reason}); showing the caption", ex.Message);
                if (!moment.Caption && Store.BoboMomentId == moment.Id)
                {
                    moment.Caption = true;
                    Store.SetBoboMoment(moment);
                }
            }
        });

        private void Show(PcBoboMoment moment, TimeSpan lifetime)
    {
        Store.SetBoboMoment(moment);
        _ = Task.Delay(lifetime, Clock).ContinueWith(_ => Store.ClearBoboMoment(moment), TaskScheduler.Default);
    }

    /// <summary>Turns the PC's listening on or off to match the setting, whenever they differ.</summary>
    private async Task SyncLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var wanted = Settings.Get().BoboVoice;
                if (Store.IsLive && Store.BoboState is { } state && state.Enabled != wanted)
                {
                    Logger.LogInformation("Turning listening for Bobo {State} on the PC", wanted ? "on" : "off");
                    await Pc.SetVoiceEnabledAsync(wanted, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Logger.LogDebug("Couldn't sync listening for Bobo: {Message}", ex.Message);
            }

            await Task.Delay(SyncEvery, Clock, cancellationToken);
        }
    }
}

/// <summary>A question Bobo asked: the id its answer comes under, what it's about, until when.</summary>
internal sealed record PendingQuestion(string Id, ConfirmAction Action, string Question, DateTimeOffset Until);
