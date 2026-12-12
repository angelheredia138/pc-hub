using System.Text;
using Whisper.net;

namespace PcHubAgent.Voice;

/// <summary>
/// Writes down what was said after "Bobo", with whisper.cpp (Whisper.net) on the CPU.
/// The model loads once, on first use, and stays loaded (~200 MB for base.en), so each
/// command costs only the transcription (~1–1.5 s on the PC).
/// </summary>
public interface ISpeechToText
{
    /// <summary>
    /// Transcribes 16 kHz mono audio.
    /// </summary>
    /// <param name="samples">The audio.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The text, possibly empty.</returns>
    Task<string> TranscribeAsync(short[] samples, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="ISpeechToText"/> through Whisper.net. One transcription at a time.
/// </summary>
public sealed class WhisperTranscriber : ISpeechToText, IDisposable
{
    /// <summary>
    /// Nudges Whisper towards Bobo's name: without it, "Bobo" comes out "bye-bye" or
    /// "bubble" half the time. Only the name: a prompt full of commands made Whisper
    /// invent those commands from keyboard noise (tested on the developer's voice, 2026-12-10).
    /// </summary>
    public const string Prompt = "Bobo is my assistant's name. Bobo.";

    private readonly string ModelPath;
    private readonly int Threads;
    private readonly SemaphoreSlim Gate = new(1, 1);
    private WhisperFactory? Factory;
    private WhisperProcessor? Processor;

    /// <summary>
    /// Initializes a new instance of the <see cref="WhisperTranscriber"/> class.
    /// </summary>
    /// <param name="modelPath">The ggml model file.</param>
    /// <param name="threads">Threads it may use.</param>
    public WhisperTranscriber(string modelPath, int threads)
    {
        ModelPath = modelPath;
        Threads = threads;
    }

    /// <inheritdoc />
    public async Task<string> TranscribeAsync(short[] samples, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            Processor ??= Load();
            var audio = new float[samples.Length];
            for (var i = 0; i < samples.Length; i++)
            {
                audio[i] = samples[i] / 32768f;
            }

            var text = new StringBuilder();
            await foreach (var segment in Processor.ProcessAsync(audio, cancellationToken))
            {
                text.Append(segment.Text);
            }

            return text.ToString().Trim();
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Processor?.Dispose();
        Factory?.Dispose();
        Gate.Dispose();
    }

    private WhisperProcessor Load()
    {
        Factory = WhisperFactory.FromPath(ModelPath);
        return Factory.CreateBuilder()
            .WithLanguage("en")
            .WithThreads(Threads)
            .WithPrompt(Prompt)
            .WithNoContext()
            .WithSingleSegment()
            .Build();
    }
}
