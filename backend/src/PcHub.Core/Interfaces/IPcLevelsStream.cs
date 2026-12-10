using System.Threading.Channels;
using PcHub.Core.Models;

namespace PcHub.Core.Interfaces;

/// <summary>
/// A live feed of how loud the PC's music is, for the bars beside Bobo.
/// </summary>
public interface IPcLevelsStream
{
    /// <summary>
    /// Subscribes to the levels as they arrive. Nothing is delivered until the next one.
    /// </summary>
    /// <returns>A subscription; dispose it to unsubscribe.</returns>
    IPcLevelsSubscription SubscribeLevels();
}

/// <summary>
/// One subscriber's feed. Coalesces: a slow reader sees only the latest levels.
/// </summary>
public interface IPcLevelsSubscription : IDisposable
{
    /// <summary>
    /// The levels.
    /// </summary>
    ChannelReader<PcLevels> Updates { get; }
}
