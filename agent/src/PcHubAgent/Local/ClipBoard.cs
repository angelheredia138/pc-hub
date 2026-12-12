using PcHubAgent.Models;
using PcHubAgent.State;

namespace PcHubAgent.Local;

/// <summary>
/// Makes a small still of a video for the hub.
/// </summary>
public interface IClipThumbnails
{
    /// <summary>
    /// Makes the thumbnail.
    /// </summary>
    /// <param name="path">The video file.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A base64 JPEG, or null if Windows has no picture for it (yet).</returns>
    Task<string?> MakeAsync(string path, CancellationToken cancellationToken);
}

/// <summary>
/// The agent's copy of GamingAutomation's recent clips, published to the Pi as the
/// <c>clips.state</c> section. GamingAutomation sends its whole list on connect, then one
/// clip at a time as each changes; this keeps the newest
/// <see cref="AgentProtocol.MaxClips"/> and adds a thumbnail to each saved clip.
/// <para>
/// A thumbnail is made once per clip, in the background, and kept by the clip's id: a
/// rename or a move to the Starred folder doesn't change the picture.
/// </para>
/// </summary>
public sealed class ClipBoard
{
    /// <summary>Tries per clip before giving up on its thumbnail; a just-saved file sometimes has none yet.</summary>
    public const int ThumbnailAttempts = 3;

    private readonly PcStateTracker Tracker;
    private readonly IClipThumbnails Thumbnails;
    private readonly ILogger<ClipBoard> Logger;
    private readonly TimeSpan RetryDelay;
    private readonly object Gate = new();
    private readonly Dictionary<string, LocalClip> Clips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> Thumbs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> Making = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Task> Pending = new();
    private bool Connected;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClipBoard"/> class.
    /// </summary>
    /// <param name="tracker">Where the clips section goes.</param>
    /// <param name="thumbnails">Makes thumbnails.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="retryDelay">The wait between thumbnail attempts; 2 s by default.</param>
    public ClipBoard(PcStateTracker tracker, IClipThumbnails thumbnails, ILogger<ClipBoard> logger, TimeSpan? retryDelay = null)
    {
        Tracker = tracker;
        Thumbnails = thumbnails;
        Logger = logger;
        RetryDelay = retryDelay ?? TimeSpan.FromSeconds(2);
    }

    /// <summary>Whether GamingAutomation is connected.</summary>
    public bool IsConnected
    {
        get
        {
            lock (Gate)
            {
                return Connected;
            }
        }
    }

    /// <summary>
    /// Whether clip naming is busy with any clip (listening for, hearing or transcribing
    /// a name). Bobo doesn't listen meanwhile, so a name is never taken for a command.
    /// </summary>
    public bool IsNaming
    {
        get
        {
            lock (Gate)
            {
                return Clips.Values.Any(c => c.Naming != null);
            }
        }
    }

    /// <summary>
    /// GamingAutomation connected and sent its newest clips: they replace the list.
    /// </summary>
    /// <param name="clips">Its clips.</param>
    public void Connect(IReadOnlyList<LocalClip> clips)
    {
        lock (Gate)
        {
            Connected = true;
            Clips.Clear();
            foreach (var clip in clips.Where(IsValid))
            {
                Clips[clip.Id!] = clip;
            }

            PublishLocked();
        }
    }

    /// <summary>
    /// One clip is new or changed.
    /// </summary>
    /// <param name="clip">The clip as it is now.</param>
    public void Upsert(LocalClip clip)
    {
        if (!IsValid(clip))
        {
            return;
        }

        lock (Gate)
        {
            Clips[clip.Id!] = clip;
            PublishLocked();
        }
    }

    /// <summary>
    /// A clip's file was deleted.
    /// </summary>
    /// <param name="id">The clip.</param>
    public void Remove(string id)
    {
        lock (Gate)
        {
            if (Clips.Remove(id))
            {
                PublishLocked();
            }
        }
    }

    /// <summary>
    /// GamingAutomation went away. The list stays, as the last known one, but nothing is
    /// being named any more.
    /// </summary>
    public void Disconnect()
    {
        lock (Gate)
        {
            Connected = false;
            foreach (var id in Clips.Where(c => c.Value.Naming != null).Select(c => c.Key).ToList())
            {
                Clips[id] = Clips[id] with { Naming = null, ListenMs = null };
            }

            PublishLocked();
        }
    }

    /// <summary>
    /// Waits for the thumbnails being made right now; for tests.
    /// </summary>
    /// <returns>A task that completes when none are being made.</returns>
    public async Task IdleAsync()
    {
        while (true)
        {
            Task[] pending;
            lock (Gate)
            {
                pending = Pending.ToArray();
            }

            if (pending.Length == 0)
            {
                return;
            }

            await Task.WhenAll(pending);
        }
    }

    private static bool IsValid(LocalClip clip) =>
        !string.IsNullOrWhiteSpace(clip.Id) && !string.IsNullOrWhiteSpace(clip.Path);

    private void PublishLocked()
    {
        var newest = Clips.Values
            .OrderByDescending(c => c.SavedAt ?? DateTimeOffset.MinValue)
            .Take(AgentProtocol.MaxClips)
            .ToList();

        // Forget the pictures of clips that dropped off the list.
        var kept = newest.Select(c => c.Id!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var id in Thumbs.Keys.Where(id => !kept.Contains(id)).ToList())
        {
            Thumbs.Remove(id);
        }

        foreach (var clip in newest)
        {
            if (clip.Save == ClipSaveStates.Saved && !Thumbs.ContainsKey(clip.Id!) && Making.Add(clip.Id!))
            {
                StartThumbnailLocked(clip.Id!, clip.Path!);
            }
        }

        Tracker.SetClips(new ClipsStateDto(
            Connected,
            newest.Select(c => new ClipDto(
                c.Id!,
                c.File ?? Path.GetFileName(c.Path!),
                c.Name,
                c.Game,
                c.SavedAt ?? DateTimeOffset.MinValue,
                c.Bytes is > 0 ? c.Bytes : null,
                c.Starred,
                c.Save ?? ClipSaveStates.Saved,
                c.Naming,
                c.Naming == ClipNamingStates.Listening ? c.ListenMs : null,
                Thumbs.GetValueOrDefault(c.Id!))).ToList()));
    }

    private void StartThumbnailLocked(string id, string path)
    {
        Task? task = null;
        task = Task.Run(async () =>
        {
            string? jpeg = null;
            for (var attempt = 1; attempt <= ThumbnailAttempts && jpeg == null; attempt++)
            {
                if (attempt > 1)
                {
                    await Task.Delay(RetryDelay);
                }

                // The clip may have been renamed or starred meanwhile: use where it is now.
                lock (Gate)
                {
                    if (!Clips.TryGetValue(id, out var current))
                    {
                        break;
                    }

                    path = current.Path!;
                }

                try
                {
                    jpeg = await Thumbnails.MakeAsync(path, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Logger.LogDebug("No thumbnail for {File} yet: {Message}", Path.GetFileName(path), ex.Message);
                }
            }

            lock (Gate)
            {
                Making.Remove(id);
                Pending.Remove(task!);
                if (Clips.ContainsKey(id))
                {
                    if (jpeg == null)
                    {
                        Logger.LogInformation("No thumbnail for clip {Id}", id);
                    }

                    Thumbs[id] = jpeg;
                    PublishLocked();
                }
            }
        });

        Pending.Add(task);
    }
}
