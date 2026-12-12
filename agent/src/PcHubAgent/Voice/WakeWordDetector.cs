using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace PcHubAgent.Voice;

/// <summary>
/// openWakeWord's streaming pipeline, run with ONNX Runtime on the CPU: every 80 ms of
/// 16 kHz audio becomes mel frames (<c>melspectrogram.onnx</c>), the last 76 frames an
/// embedding (<c>embedding_model.onnx</c>), and the last 16 embeddings a 0–1 score from the
/// wake word's own model (<c>bobo.onnx</c>). A port of <c>openwakeword.utils.AudioFeatures</c>
/// and <c>Model.predict</c>, so a model trained there scores the same here.
/// </summary>
public sealed class WakeWordDetector : IDisposable
{
    /// <summary>Samples per step: 80 ms at 16 kHz.</summary>
    public const int ChunkSamples = 1280;

    private const int MelBins = 32;
    private const int MelWindow = 76;
    private const int EmbeddingSize = 96;
    private const int ExtraSamples = 160 * 3;
    private const int MaxMelFrames = 10 * 97;
    private const int MaxEmbeddings = 120;

    /// <summary>openWakeWord ignores the first few scores while its buffers fill.</summary>
    private const int WarmUpSteps = 5;

    private readonly InferenceSession Mel;
    private readonly InferenceSession Embedding;
    private readonly InferenceSession Wake;
    private readonly string MelInput;
    private readonly string EmbeddingInput;
    private readonly string WakeInput;
    private readonly int WakeFrames;

    private readonly short[] Raw = new short[ChunkSamples + ExtraSamples];
    private readonly List<float[]> MelFrames = new();
    private readonly List<float[]> Embeddings = new();
    private readonly short[] Pending = new short[ChunkSamples];
    private int PendingCount;
    private int Steps;

    /// <summary>
    /// Initializes a new instance of the <see cref="WakeWordDetector"/> class.
    /// </summary>
    /// <param name="folder">Holds <c>melspectrogram.onnx</c> and <c>embedding_model.onnx</c>.</param>
    /// <param name="wakeModel">The wake word's model file.</param>
    public WakeWordDetector(string folder, string wakeModel)
    {
        var options = new SessionOptions
        {
            IntraOpNumThreads = 1,
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL
        };
        Mel = new InferenceSession(Path.Combine(folder, "melspectrogram.onnx"), options);
        Embedding = new InferenceSession(Path.Combine(folder, "embedding_model.onnx"), options);
        Wake = new InferenceSession(wakeModel, options);
        MelInput = Mel.InputMetadata.Keys.First();
        EmbeddingInput = Embedding.InputMetadata.Keys.First();
        WakeInput = Wake.InputMetadata.Keys.First();
        WakeFrames = Wake.InputMetadata[WakeInput].Dimensions[1];

        for (var i = 0; i < MelWindow; i++)
        {
            MelFrames.Add(Enumerable.Repeat(1f, MelBins).ToArray());
        }

        // As openWakeWord does: start the embeddings from 4 s of quiet noise.
        var random = new Random(1);
        var noise = new short[MicCapture.SampleRate * 4];
        for (var i = 0; i < noise.Length; i++)
        {
            noise[i] = (short)random.Next(-1000, 1000);
        }

        foreach (var chunk in noise.Chunk(ChunkSamples))
        {
            Step(chunk, score: false);
        }

        Steps = 0;
    }

    /// <summary>
    /// Feeds samples in; calls <paramref name="onScore"/> once per 80 ms step with its score.
    /// </summary>
    /// <param name="samples">16 kHz mono samples.</param>
    /// <param name="count">How many of them to use.</param>
    /// <param name="onScore">Gets each step's score, 0–1.</param>
    public void Add(short[] samples, int count, Action<float> onScore)
    {
        var offset = 0;
        while (offset < count)
        {
            var take = Math.Min(ChunkSamples - PendingCount, count - offset);
            Array.Copy(samples, offset, Pending, PendingCount, take);
            PendingCount += take;
            offset += take;
            if (PendingCount == ChunkSamples)
            {
                PendingCount = 0;
                onScore(Step(Pending, score: true));
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Mel.Dispose();
        Embedding.Dispose();
        Wake.Dispose();
    }

    private float Step(short[] chunk, bool score)
    {
        // The last 1280 + 480 samples: the extra 3 hops let the new mel frames line up.
        Array.Copy(Raw, ChunkSamples, Raw, 0, ExtraSamples);
        Array.Copy(chunk, 0, Raw, ExtraSamples, ChunkSamples);

        var audio = new DenseTensor<float>(new[] { 1, Raw.Length });
        for (var i = 0; i < Raw.Length; i++)
        {
            audio[0, i] = Raw[i];
        }

        using (var melOut = Mel.Run(new[] { NamedOnnxValue.CreateFromTensor(MelInput, audio) }))
        {
            var spec = melOut.First().AsTensor<float>();
            var frames = spec.Dimensions[^2];
            for (var f = 0; f < frames; f++)
            {
                var row = new float[MelBins];
                for (var b = 0; b < MelBins; b++)
                {
                    row[b] = (spec.GetValue((f * MelBins) + b) / 10f) + 2f;
                }

                MelFrames.Add(row);
            }
        }

        if (MelFrames.Count > MaxMelFrames)
        {
            MelFrames.RemoveRange(0, MelFrames.Count - MaxMelFrames);
        }

        var window = new DenseTensor<float>(new[] { 1, MelWindow, MelBins, 1 });
        var start = MelFrames.Count - MelWindow;
        for (var f = 0; f < MelWindow; f++)
        {
            for (var b = 0; b < MelBins; b++)
            {
                window[0, f, b, 0] = MelFrames[start + f][b];
            }
        }

        using (var embOut = Embedding.Run(new[] { NamedOnnxValue.CreateFromTensor(EmbeddingInput, window) }))
        {
            Embeddings.Add(embOut.First().AsTensor<float>().ToArray());
        }

        if (Embeddings.Count > MaxEmbeddings)
        {
            Embeddings.RemoveRange(0, Embeddings.Count - MaxEmbeddings);
        }

        if (!score || Embeddings.Count < WakeFrames)
        {
            return 0;
        }

        var features = new DenseTensor<float>(new[] { 1, WakeFrames, EmbeddingSize });
        var first = Embeddings.Count - WakeFrames;
        for (var t = 0; t < WakeFrames; t++)
        {
            for (var k = 0; k < EmbeddingSize; k++)
            {
                features[0, t, k] = Embeddings[first + t][k];
            }
        }

        using var wakeOut = Wake.Run(new[] { NamedOnnxValue.CreateFromTensor(WakeInput, features) });
        var value = wakeOut.First().AsTensor<float>().GetValue(0);
        return ++Steps <= WarmUpSteps ? 0 : value;
    }
}
