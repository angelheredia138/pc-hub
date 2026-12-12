using Microsoft.Extensions.Options;
using PcHubAgent.Configuration;
using PcHubAgent.Local;
using PcHubAgent.Models;
using PcHubAgent.Pc;
using PcHubAgent.State;

namespace PcHubAgent.Voice;

/// <summary>
/// Turns listening for "Bobo" on or off.
/// </summary>
public interface IVoiceControl
{
    /// <summary>
    /// Opens (true) or closes the mic.
    /// </summary>
    /// <param name="enabled">Whether to listen.</param>
    void SetEnabled(bool enabled);

    /// <summary>
    /// Listens once without the wake word (the chime, then until a short quiet), and sends
    /// all of what was said under <paramref name="id"/>: the answer to Bobo's question.
    /// </summary>
    /// <param name="id">The id the answer comes back under.</param>
    /// <returns>False when the mic isn't open.</returns>
    bool ListenOnce(string id);

    /// <summary>Ignores the wake word for <paramref name="time"/> from now (Bobo is talking).</summary>
    /// <param name="time">How long.</param>
    void QuietFor(TimeSpan time);
}

/// <summary>
/// Listens for "Bobo" on the headset mic, all the time it's enabled:
/// <list type="number">
/// <item>The wake word model scores every 80 ms, while the last few seconds are kept in
/// memory (<see cref="AudioRing"/>).</item>
/// <item>On a wake: the listening chime, <see cref="BoboPhases.Listening"/>, and the
/// command is recorded until a short quiet (<see cref="SpeechEndpoint"/>).</item>
/// <item><see cref="BoboPhases.Thinking"/>: Whisper writes down the seconds before the
/// wake word plus the command, so "clip that, Bobo" works too.</item>
/// <item>Whisper often leaves the name out; the wake word already heard it, so the text is
/// still the command (with only what came after the wake written down again, if somebody
/// was talking before it).</item>
/// <item>No command in it: <see cref="BoboPhases.Missed"/> with what was heard, which the
/// Pi shows as "Didn't catch that". Otherwise <see cref="BoboPhases.Heard"/> with the command, which the Pi
/// acts on.</item>
/// </list>
/// A wake needs the score to have dropped below the line since the last one, so one
/// "Bobo" can't wake him twice; a second command may follow as soon as the first is
/// written down. The seconds before a wake never reach back into the previous command.
/// Nothing is written to disk. It doesn't listen while clip naming does, so a clip's
/// name is never taken for a command.
/// </summary>
public sealed class VoiceListener : BackgroundService, IVoiceControl
{
    private static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AfterCommand = TimeSpan.FromMilliseconds(300);

    // About how long "Bobo" takes to say: the wake fires as it ends.
    private static readonly TimeSpan NameLength = TimeSpan.FromSeconds(1);

    private readonly VoiceOptions Options;
    private readonly IAgentEventSink Events;
    private readonly PcStateTracker Tracker;
    private readonly ISoundControl Sound;
    private readonly ClipBoard Clips;
    private readonly ILogger<VoiceListener> Logger;
    private readonly object Gate = new();
    private readonly string Folder;
    private volatile bool Enabled = true;
    private MicCapture? Mic;
    private WakeWordDetector? Detector;
    private ISpeechToText? Whisper;
    private AudioRing? Ring;
    private SpeechEndpoint? Endpoint;
    private string? Problem;

    // The capture thread's state machine.
    private volatile Phase Now = Phase.Idle;
    private long SamplesSinceWake;
    private string WakeId = string.Empty;
    private long QuietUntilTicks;
    private bool Armed = true;
    private long Written;
    private long LastCommandEnd;
    private volatile string? AnswerFor;
    private bool IsAnswer;

    /// <summary>
    /// Initializes a new instance of the <see cref="VoiceListener"/> class.
    /// </summary>
    /// <param name="options">The voice settings.</param>
    /// <param name="events">Where <see cref="BoboVoiceEvent"/>s go.</param>
    /// <param name="tracker">Where the voice section of the PC's state goes.</param>
    /// <param name="sound">For the listening chime.</param>
    /// <param name="clips">To stay quiet while a clip is being named.</param>
    /// <param name="logger">The logger instance.</param>
    public VoiceListener(
        IOptions<VoiceOptions> options,
        IAgentEventSink events,
        PcStateTracker tracker,
        ISoundControl sound,
        ClipBoard clips,
        ILogger<VoiceListener> logger)
    {
        Options = options.Value;
        Events = events;
        Tracker = tracker;
        Sound = sound;
        Clips = clips;
        Logger = logger;
        Folder = string.IsNullOrWhiteSpace(Options.ModelFolder) ? HearBoboCommand.DefaultModels : Options.ModelFolder;
    }

    private enum Phase
    {
        Idle,
        Listening,
        Thinking
    }

    /// <summary>The allowlisted apps and sites, as the Pi sees them.</summary>
    public IReadOnlyList<BoboAppDto> Apps => Options.Apps
        .Select(a => new BoboAppDto(
            a.Key,
            string.IsNullOrWhiteSpace(a.Value.Label) ? a.Key : a.Value.Label,
            a.Value.Aliases.ToList()))
        .OrderBy(a => a.Key, StringComparer.Ordinal)
        .ToList();

    /// <inheritdoc />
    public void SetEnabled(bool enabled)
    {
        if (Enabled == enabled)
        {
            return;
        }

        Enabled = enabled;
        Logger.LogInformation("Listening for Bobo turned {State}", enabled ? "on" : "off");
        if (!enabled)
        {
            StopMic();
        }

        PublishState();
    }

    /// <inheritdoc />
    public void QuietFor(TimeSpan time) => Interlocked.Exchange(ref QuietUntilTicks, (DateTime.UtcNow + time).Ticks);

    /// <inheritdoc />
    public bool ListenOnce(string id)
    {
        lock (Gate)
        {
            if (!Enabled || Mic is not { HasFailed: false })
            {
                return false;
            }
        }

        // Picked up on the capture thread, as soon as nothing else is going on.
        AnswerFor = id;
        Logger.LogInformation("Listening for an answer ({Id})", id);
        return true;
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        StopMic();
        Detector?.Dispose();
        (Whisper as IDisposable)?.Dispose();
        base.Dispose();
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        PublishState();
        while (!stoppingToken.IsCancellationRequested)
        {
            if (Enabled && (Mic == null || Mic.HasFailed))
            {
                await TryStartAsync();
            }

            try
            {
                await Task.Delay(RetryEvery, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        StopMic();
    }

    private async Task TryStartAsync()
    {
        StopMic();
        try
        {
            var wakeModel = Path.Combine(Folder, "bobo.onnx");
            var whisperModel = Path.IsPathRooted(Options.WhisperModel) ? Options.WhisperModel : Path.Combine(Folder, Options.WhisperModel);
            var missing = new[] { wakeModel, Path.Combine(Folder, "melspectrogram.onnx"), Path.Combine(Folder, "embedding_model.onnx"), whisperModel }
                .FirstOrDefault(f => !File.Exists(f));
            if (missing != null)
            {
                SetProblem($"{Path.GetFileName(missing)} is missing from {Path.GetDirectoryName(missing)}.");
                return;
            }

            Detector ??= new WakeWordDetector(Folder, wakeModel);
            Whisper ??= new WhisperTranscriber(whisperModel, Options.WhisperThreads);
            var rate = MicCapture.SampleRate;
            Ring = new AudioRing((int)((Options.Before + Options.MaxCommand + TimeSpan.FromSeconds(1)).TotalSeconds * rate));
            Endpoint = new SpeechEndpoint(rate, Options.WaitForSpeech, Options.EndSilence, Options.MaxCommand);
            Now = Phase.Idle;
            Armed = true;
            Written = 0;
            LastCommandEnd = 0;

            var mic = await MicCapture.StartAsync(Options.Microphone, OnSamples);
            if (!Enabled)
            {
                mic.Dispose();
                return;
            }

            lock (Gate)
            {
                Mic = mic;
            }

            Logger.LogInformation("Listening for Bobo on {Mic}", mic.DeviceName);
            SetProblem(null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogWarning("Can't listen for Bobo: {Message}", ex.Message);
            SetProblem(ex.Message);
        }
    }

    private void StopMic()
    {
        MicCapture? mic;
        lock (Gate)
        {
            mic = Mic;
            Mic = null;
        }

        mic?.Dispose();
        PublishState();
    }

    private void SetProblem(string? problem)
    {
        Problem = problem;
        PublishState();
    }

    private void PublishState()
    {
        bool listening;
        lock (Gate)
        {
            listening = Mic is { HasFailed: false };
        }

        Tracker.SetBobo(new BoboStateDto(Enabled, listening, Enabled ? Problem : null, Apps));
    }

    /// <summary>On the capture thread, every ~20 ms.</summary>
    private void OnSamples(short[] buffer, int count)
    {
        var samples = buffer.AsSpan(0, count);
        Ring!.Write(samples);
        Written += count;
        var ended = Endpoint!.Add(samples);

        if (Now == Phase.Idle && AnswerFor is { } answerFor && !Clips.IsNaming)
        {
            AnswerFor = null;
            Wake(0, answerFor);
        }
        else if (Now == Phase.Listening)
        {
            SamplesSinceWake += count;
            if (ended)
            {
                Transcribe();
            }
        }

        // The detector keeps running in every phase so its buffers stay continuous. One
        // "Bobo" scores above the line for several frames in a row: only the first counts.
        var woke = false;
        var top = 0f;
        Detector!.Add(buffer, count, score =>
        {
            if (score < Options.Threshold)
            {
                Armed = true;
            }
            else if (Armed)
            {
                Armed = false;
                woke = true;
                top = score;
            }
        });

        if (!woke)
        {
            return;
        }

        var busy = Now != Phase.Idle ? Now.ToString().ToLowerInvariant()
            : Clips.IsNaming ? "naming a clip"
            : DateTime.UtcNow.Ticks < Interlocked.Read(ref QuietUntilTicks) ? "just answered"
            : null;
        if (busy == null)
        {
            Wake(top);
        }
        else
        {
            Logger.LogInformation("Heard Bobo ({Score:0.00}) but ignored it: {Busy}", top, busy);
        }
    }

    /// <summary>Starts taking a command, or with <paramref name="answerId"/> the answer to a question.</summary>
    private void Wake(float score, string? answerId = null)
    {
        Now = Phase.Listening;
        SamplesSinceWake = 0;
        IsAnswer = answerId != null;
        WakeId = answerId ?? Guid.NewGuid().ToString("N")[..12];
        // Not "speaking": the wake word fires as "Bobo" ends, so quiet now means the
        // command hasn't started yet, and it gets the full wait.
        Endpoint!.Begin(echo: Options.ChimeEcho);
        try
        {
            Sound.Play(SoundNames.Listen);
        }
        catch (PcControlException ex)
        {
            Logger.LogDebug("No listening chime: {Message}", ex.Message);
        }

        if (!IsAnswer)
        {
            Logger.LogInformation("Heard Bobo ({Id}, {Score:0.00})", WakeId, score);
        }

        Events.Publish(new BoboVoiceEvent(0, BoboPhases.Listening, WakeId));
    }

    private void Transcribe()
    {
        Now = Phase.Thinking;
        var id = WakeId;
        if (IsAnswer)
        {
            TranscribeAnswer(id);
            return;
        }

        // The seconds before the wake, for "clip that, Bobo", but never back into the last
        // command: a quick second "Bobo" would hear the first one again.
        var before = Math.Min(
            (long)(Options.Before.TotalSeconds * MicCapture.SampleRate),
            Math.Max(0, Written - SamplesSinceWake - LastCommandEnd));
        LastCommandEnd = Written;
        var audio = Ring!.Last((int)Math.Min(int.MaxValue, before + SamplesSinceWake));
        var wakeAt = (int)(audio.Length - Math.Min(audio.Length, SamplesSinceWake));
        var talkedBefore = SpeechEndpoint.HasSpeech(
            audio, 0, wakeAt - (int)(NameLength.TotalSeconds * MicCapture.SampleRate), MicCapture.SampleRate, Endpoint!.SpeechLevel);
        Events.Publish(new BoboVoiceEvent(0, BoboPhases.Thinking, id));

        _ = Task.Run(async () =>
        {
            string? command = null;
            var text = string.Empty;
            try
            {
                // Always transcribed, even with nothing said after the name: the seconds
                // before it may hold the command ("clip that, Bobo").
                text = (await Whisper!.TranscribeAsync(audio, CancellationToken.None)).Trim();
                command = BoboPhrase.Extract(text);
                Logger.LogInformation("Bobo {Id} heard \"{Text}\"", id, text);

                // Whisper often leaves the name out ("Bobo, play" comes back "Play."), but the
                // wake word already heard it. With nobody talking before the name, all of it is
                // the command; otherwise only what came after the wake is written down again.
                if (command == null && text.Length > 0)
                {
                    if (talkedBefore)
                    {
                        var start = Math.Max(0, wakeAt - (int)(0.25 * MicCapture.SampleRate));
                        text = (await Whisper!.TranscribeAsync(audio[start..], CancellationToken.None)).Trim();
                        Logger.LogInformation("Bobo {Id} heard after the name \"{Text}\"", id, text);
                        command = BoboPhrase.Extract(text);
                    }

                    command ??= BoboPhrase.Command(text);
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Couldn't transcribe what was said to Bobo: {Message}", ex.Message);
            }

            // Just his name, or nothing at all: the Pi says "Didn't catch that" with what was
            // heard, so a miss is never silent.
            if (string.IsNullOrEmpty(command))
            {
                Logger.LogInformation("Bobo {Id}: no command", id);
                Events.Publish(new BoboVoiceEvent(0, BoboPhases.Missed, id, text.Length > 0 ? text : null));
            }
            else
            {
                Logger.LogInformation("Bobo {Id} command: \"{Command}\"", id, command);
                Events.Publish(new BoboVoiceEvent(0, BoboPhases.Heard, id, command));
            }

            Interlocked.Exchange(ref QuietUntilTicks, (DateTime.UtcNow + AfterCommand).Ticks);
            Now = Phase.Idle;
        });
    }

    /// <summary>An answer ("yes", "no"): only what was said after the chime, all of it.</summary>
    private void TranscribeAnswer(string id)
    {
        var audio = Ring!.Last((int)Math.Min(int.MaxValue, SamplesSinceWake));
        LastCommandEnd = Written;
        Events.Publish(new BoboVoiceEvent(0, BoboPhases.Thinking, id));
        _ = Task.Run(async () =>
        {
            var text = string.Empty;
            try
            {
                text = (await Whisper!.TranscribeAsync(audio, CancellationToken.None)).Trim();
                Logger.LogInformation("Answer {Id}: \"{Text}\"", id, text);
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Couldn't transcribe the answer: {Message}", ex.Message);
            }

            Events.Publish(text.Length > 0
                ? new BoboVoiceEvent(0, BoboPhases.Heard, id, text)
                : new BoboVoiceEvent(0, BoboPhases.Missed, id));
            Interlocked.Exchange(ref QuietUntilTicks, (DateTime.UtcNow + AfterCommand).Ticks);
            Now = Phase.Idle;
        });
    }
}
