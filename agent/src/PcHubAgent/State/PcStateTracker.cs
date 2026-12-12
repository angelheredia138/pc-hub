using PcHubAgent.Models;

namespace PcHubAgent.State;

/// <summary>
/// The agent's model of the PC itself: its audio and what's playing. Like
/// <see cref="CallStateTracker"/>, a change emits exactly one event under the shared
/// lock, and setting the same state again emits nothing.
/// </summary>
public class PcStateTracker
{
    private readonly IAgentEventSink Sink;
    private readonly AgentSequence Sequence;

    private AudioStateDto? Audio;
    private MediaStateDto? Media;
    private DisplayStateDto? Display;
    private ClipsStateDto? Clips;
    private BoboStateDto? Bobo;

    /// <summary>
    /// Initializes a new instance of the <see cref="PcStateTracker"/> class.
    /// </summary>
    /// <param name="sink">Where events go.</param>
    /// <param name="sequence">The agent's sequence, shared with the Discord tracker.</param>
    public PcStateTracker(IAgentEventSink sink, AgentSequence sequence)
    {
        Sink = sink;
        Sequence = sequence;
    }

    /// <summary>
    /// The current PC state.
    /// </summary>
    /// <returns>The state.</returns>
    public PcStateDto Current()
    {
        lock (Sequence.Gate)
        {
            return new PcStateDto(Audio, Media, Display, Clips, Bobo);
        }
    }

    /// <summary>
    /// Replaces the audio section.
    /// </summary>
    /// <param name="audio">The new state; null if it can't be read.</param>
    /// <returns>True if it changed and an event was published.</returns>
    public bool SetAudio(AudioStateDto? audio)
    {
        lock (Sequence.Gate)
        {
            if (Equals(Audio, audio))
            {
                return false;
            }

            Audio = audio;
            Sink.Publish(new AudioStateEvent(Sequence.Next(), audio));
            return true;
        }
    }

    /// <summary>
    /// Replaces the media section.
    /// </summary>
    /// <param name="media">The session to show; null if none.</param>
    /// <returns>True if it changed and an event was published.</returns>
    public bool SetMedia(MediaStateDto? media)
    {
        lock (Sequence.Gate)
        {
            if (Equals(Media, media))
            {
                return false;
            }

            Media = media;
            Sink.Publish(new MediaStateEvent(Sequence.Next(), media));
            return true;
        }
    }

    /// <summary>
    /// Replaces the display section.
    /// </summary>
    /// <param name="display">The second monitor; null if none is configured.</param>
    /// <returns>True if it changed and an event was published.</returns>
    public bool SetDisplay(DisplayStateDto? display)
    {
        lock (Sequence.Gate)
        {
            if (Equals(Display, display))
            {
                return false;
            }

            Display = display;
            Sink.Publish(new DisplayStateEvent(Sequence.Next(), display));
            return true;
        }
    }

    /// <summary>
    /// Replaces the clips section.
    /// </summary>
    /// <param name="clips">GamingAutomation's recent clips.</param>
    /// <returns>True if it changed and an event was published.</returns>
    public bool SetClips(ClipsStateDto? clips)
    {
        lock (Sequence.Gate)
        {
            if (Equals(Clips, clips))
            {
                return false;
            }

            Clips = clips;
            Sink.Publish(new ClipsStateEvent(Sequence.Next(), clips));
            return true;
        }
    }

    /// <summary>
    /// Replaces the voice section, emitting an event if it changed.
    /// </summary>
    /// <param name="bobo">The new state.</param>
    /// <returns>True if it changed.</returns>
    public bool SetBobo(BoboStateDto? bobo)
    {
        lock (Sequence.Gate)
        {
            if (Equals(Bobo, bobo))
            {
                return false;
            }

            Bobo = bobo;
            Sink.Publish(new BoboStateEvent(Sequence.Next(), bobo));
            return true;
        }
    }
}
