using Microsoft.Extensions.Logging.Abstractions;
using PcHubAgent.Local;
using PcHubAgent.Models;
using PcHubAgent.State;

namespace PcHubAgent.Tests;

/// <summary>
/// GamingAutomation's side of the local pipe: the lines its JavaScriptSerializer writes,
/// and the commands the agent writes back.
/// </summary>
public class LocalProtocolTests
{
    [Fact]
    public void ParsesAHelloAsGamingAutomationWritesIt()
    {
        // JavaScriptSerializer: plain names, \u-escaped punctuation, a local ISO time with offset.
        const string line = "{\"type\":\"hello\",\"clips\":[{\"id\":\"Replay 2026-12-09 18-23-51\","
            + "\"path\":\"D:\\\\clips\\\\Replay 2026-12-09 18-23-51 - jett ace.mp4\",\"file\":\"Replay 2026-12-09 18-23-51 - jett ace.mp4\","
            + "\"name\":\"jett ace\",\"game\":\"VALORANT\",\"savedAt\":\"2026-12-09T18:23:51.0000000-06:00\",\"bytes\":61000000,"
            + "\"starred\":false,\"save\":\"saved\",\"naming\":null,\"listenMs\":0}]}";

        var message = LocalProtocol.Parse(line);

        Assert.NotNull(message);
        Assert.Equal(LocalMessageTypes.Hello, message!.Type);
        var clip = Assert.Single(message.Clips!);
        Assert.Equal("Replay 2026-12-09 18-23-51", clip.Id);
        Assert.Equal(@"D:\clips\Replay 2026-12-09 18-23-51 - jett ace.mp4", clip.Path);
        Assert.Equal("jett ace", clip.Name);
        Assert.Equal(61000000, clip.Bytes);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 18, 23, 51, TimeSpan.FromHours(-6)), clip.SavedAt);
        Assert.Null(clip.Naming);
    }

    [Fact]
    public void ParsesAResult()
    {
        var message = LocalProtocol.Parse("{\"type\":\"result\",\"req\":\"r7\",\"ok\":false,\"error\":\"The clip is still saving.\"}");

        Assert.Equal("r7", message!.Req);
        Assert.False(message.Ok);
        Assert.Equal("The clip is still saving.", message.Error);
    }

    [Fact]
    public void ALineThatIsntJsonIsIgnored()
    {
        Assert.Null(LocalProtocol.Parse("{not json"));
        Assert.False(LocalProtocol.IsJson("mute"));
        Assert.True(LocalProtocol.IsJson("  {\"type\":\"hello\"}"));
    }

    [Fact]
    public void WritesACommandGamingAutomationCanRead()
    {
        var line = LocalProtocol.Command("r1", "star", "Replay 1", true);

        Assert.Equal("{\"type\":\"command\",\"req\":\"r1\",\"cmd\":\"star\",\"id\":\"Replay 1\",\"value\":true}", line);
    }
}

/// <summary>
/// The agent's copy of the clips: newest first, capped, with a thumbnail added once per clip.
/// </summary>
public class ClipBoardTests
{
    [Fact]
    public async Task PublishesNewestFirstWithAThumbnailOnceSaved()
    {
        var (board, sink, thumbs) = Make();

        board.Connect(new[] { Clip("Replay 1", minute: 1), Clip("Replay 2", minute: 2) });
        await board.IdleAsync();

        var state = LastClips(sink);
        Assert.True(state.Connected);
        Assert.Equal(new[] { "Replay 2", "Replay 1" }, state.Clips.Select(c => c.Id));
        Assert.All(state.Clips, c => Assert.Equal("jpeg:" + c.Id, c.ThumbnailJpeg));
        Assert.Equal(2, thumbs.Calls.Count);
    }

    [Fact]
    public async Task NoThumbnailWhileSavingAndOnlyOneAfter()
    {
        var (board, sink, thumbs) = Make();
        board.Connect(Array.Empty<LocalClip>());

        board.Upsert(Clip("Replay 1", save: ClipSaveStates.Saving));
        await board.IdleAsync();
        Assert.Empty(thumbs.Calls);
        Assert.Null(LastClips(sink).Clips[0].Bytes);

        board.Upsert(Clip("Replay 1"));
        await board.IdleAsync();

        // Renamed: same id, new path. The picture is kept.
        board.Upsert(Clip("Replay 1", name: "jett ace"));
        await board.IdleAsync();

        Assert.Single(thumbs.Calls);
        var clip = Assert.Single(LastClips(sink).Clips);
        Assert.Equal("jett ace", clip.Name);
        Assert.Equal("jpeg:Replay 1", clip.ThumbnailJpeg);
    }

    [Fact]
    public async Task AThumbnailIsRetriedThenGivenUp()
    {
        var (board, sink, thumbs) = Make();
        thumbs.Fail = true;

        board.Connect(new[] { Clip("Replay 1") });
        await board.IdleAsync();

        Assert.Equal(ClipBoard.ThumbnailAttempts, thumbs.Calls.Count);
        Assert.Null(LastClips(sink).Clips[0].ThumbnailJpeg);

        // Later changes don't start it all over again.
        board.Upsert(Clip("Replay 1", starred: true));
        await board.IdleAsync();
        Assert.Equal(ClipBoard.ThumbnailAttempts, thumbs.Calls.Count);
    }

    [Fact]
    public void KeepsTheNewestTwenty()
    {
        var (board, sink, _) = Make();

        board.Connect(Enumerable.Range(0, 25).Select(i => Clip("Replay " + i, minute: i, save: ClipSaveStates.Saving)).ToList());

        var state = LastClips(sink);
        Assert.Equal(AgentProtocol.MaxClips, state.Clips.Count);
        Assert.Equal("Replay 24", state.Clips[0].Id);
        Assert.Equal("Replay 5", state.Clips[^1].Id);
    }

    [Fact]
    public void TheCountdownOnlyComesWithListening()
    {
        var (board, sink, _) = Make();
        board.Connect(Array.Empty<LocalClip>());

        board.Upsert(Clip("Replay 1", save: ClipSaveStates.Saving) with { Naming = ClipNamingStates.Listening, ListenMs = 3000 });
        Assert.Equal(3000, LastClips(sink).Clips[0].ListenMs);

        board.Upsert(Clip("Replay 1", save: ClipSaveStates.Saving) with { Naming = ClipNamingStates.Talking, ListenMs = 3000 });
        Assert.Null(LastClips(sink).Clips[0].ListenMs);
    }

    [Fact]
    public void DisconnectingKeepsTheListButStopsNaming()
    {
        var (board, sink, _) = Make();
        board.Connect(new[] { Clip("Replay 1", save: ClipSaveStates.Saving) with { Naming = ClipNamingStates.Talking } });

        board.Disconnect();

        var state = LastClips(sink);
        Assert.False(state.Connected);
        var clip = Assert.Single(state.Clips);
        Assert.Null(clip.Naming);
    }

    [Fact]
    public void ADeletedClipLeaves()
    {
        var (board, sink, _) = Make();
        board.Connect(new[] { Clip("Replay 1", save: ClipSaveStates.Saving), Clip("Replay 2", minute: 2, save: ClipSaveStates.Saving) });

        board.Remove("Replay 1");

        Assert.Equal("Replay 2", Assert.Single(LastClips(sink).Clips).Id);
    }

    [Fact]
    public void ClipsWithoutAnIdOrPathAreIgnored()
    {
        var (board, sink, _) = Make();
        board.Connect(Array.Empty<LocalClip>());
        var before = sink.Messages.Count;

        board.Upsert(Clip("Replay 1") with { Path = null });
        board.Upsert(Clip("Replay 1") with { Id = " " });

        Assert.Equal(before, sink.Messages.Count);
    }

    [Fact]
    public void AnUnchangedClipPublishesNothing()
    {
        var (board, sink, _) = Make();
        board.Connect(new[] { Clip("Replay 1", save: ClipSaveStates.Saving) });
        var before = sink.Messages.Count;

        board.Upsert(Clip("Replay 1", save: ClipSaveStates.Saving));

        Assert.Equal(before, sink.Messages.Count);
    }

    internal static LocalClip Clip(string id, int minute = 0, string save = ClipSaveStates.Saved, string? name = null, bool starred = false)
    {
        var file = name == null ? id + ".mp4" : $"{id} - {name}.mp4";
        return new LocalClip(
            id,
            (starred ? @"D:\clips\Starred\" : @"D:\clips\") + file,
            file,
            name,
            "VALORANT",
            new DateTimeOffset(2026, 12, 9, 18, minute, 0, TimeSpan.FromHours(-6)),
            save == ClipSaveStates.Saved ? 1000 : 0,
            starred,
            save,
            null,
            0);
    }

    internal static (ClipBoard Board, RecordingSink Sink, FakeThumbnails Thumbs) Make()
    {
        var sink = new RecordingSink();
        var thumbs = new FakeThumbnails();
        var board = new ClipBoard(new PcStateTracker(sink, new AgentSequence()), thumbs, NullLogger<ClipBoard>.Instance, TimeSpan.Zero);
        return (board, sink, thumbs);
    }

    internal static ClipsStateDto LastClips(RecordingSink sink) =>
        Assert.IsType<ClipsStateEvent>(sink.Messages.Last(m => m is ClipsStateEvent)).Clips!;

    internal sealed class RecordingSink : IAgentEventSink
    {
        private readonly object Gate = new();
        private readonly List<AgentMessage> List = new();

        public List<AgentMessage> Messages
        {
            get
            {
                lock (Gate)
                {
                    return List.ToList();
                }
            }
        }

        public void Publish(AgentMessage message)
        {
            lock (Gate)
            {
                List.Add(message);
            }
        }
    }

    internal sealed class FakeThumbnails : IClipThumbnails
    {
        private readonly object Gate = new();
        private readonly List<string> List = new();

        public bool Fail { get; set; }

        public List<string> Calls
        {
            get
            {
                lock (Gate)
                {
                    return List.ToList();
                }
            }
        }

        public Task<string?> MakeAsync(string path, CancellationToken cancellationToken)
        {
            lock (Gate)
            {
                List.Add(path);
            }

            if (Fail)
            {
                return Task.FromResult<string?>(null);
            }

            // Named after the id, whatever the file's called now.
            var stem = Path.GetFileNameWithoutExtension(path);
            var cut = stem.IndexOf(" - ", StringComparison.Ordinal);
            return Task.FromResult<string?>("jpeg:" + (cut > 0 ? stem[..cut] : stem));
        }
    }
}

/// <summary>
/// The clip session over the pipe: GamingAutomation's messages in, the hub's commands out.
/// </summary>
public class ClipLinkTests
{
    [Fact]
    public async Task ACommandIsAnsweredByItsResult()
    {
        var (board, sink, _) = ClipBoardTests.Make();
        var link = new ClipLink(board, NullLogger<ClipLink>.Instance);
        var pipe = new FakePipe();
        var serving = link.ServeAsync("{\"type\":\"hello\",\"clips\":[]}", pipe.Reader, pipe.Writer, CancellationToken.None);

        var sending = link.SendAsync("star", "Replay 1", true, CancellationToken.None);
        var line = await pipe.NextWrittenAsync();
        Assert.Contains("\"req\":\"r1\"", line);
        Assert.Contains("\"cmd\":\"star\"", line);

        pipe.Say("{\"type\":\"result\",\"req\":\"r1\",\"ok\":true}");
        Assert.Null(await sending);

        var refused = link.SendAsync("undoName", "Replay 1", null, CancellationToken.None);
        await pipe.NextWrittenAsync();
        pipe.Say("{\"type\":\"result\",\"req\":\"r2\",\"ok\":false,\"error\":\"The clip is still saving.\"}");
        Assert.Equal("The clip is still saving.", await refused);

        pipe.Close();
        await serving;
        Assert.False(ClipBoardTests.LastClips(sink).Connected);
    }

    [Fact]
    public async Task ClipMessagesReachTheBoard()
    {
        var (board, sink, _) = ClipBoardTests.Make();
        var link = new ClipLink(board, NullLogger<ClipLink>.Instance);
        var pipe = new FakePipe();
        var serving = link.ServeAsync("{\"type\":\"hello\",\"clips\":[]}", pipe.Reader, pipe.Writer, CancellationToken.None);

        pipe.Say("{\"type\":\"clip\",\"clip\":{\"id\":\"Replay 1\",\"path\":\"D:\\\\Replay 1.mp4\",\"save\":\"saving\",\"naming\":\"listening\",\"listenMs\":3000}}");
        pipe.Close();
        await serving;

        var clip = Assert.Single(ClipBoardTests.LastClips(sink).Clips);
        Assert.Equal("Replay 1", clip.Id);
        Assert.Null(clip.Naming); // the session ended, so nothing is listening any more
    }

    [Fact]
    public async Task WithoutGamingAutomationACommandSaysSo()
    {
        var (board, _, _) = ClipBoardTests.Make();
        var link = new ClipLink(board, NullLogger<ClipLink>.Instance);

        var error = await link.SendAsync("star", "Replay 1", true, CancellationToken.None);

        Assert.Equal("GamingAutomation isn't running on the PC.", error);
    }

    /// <summary>A pipe in memory: lines said by GamingAutomation, lines written by the agent.</summary>
    private sealed class FakePipe
    {
        private readonly System.Threading.Channels.Channel<string?> Incoming = System.Threading.Channels.Channel.CreateUnbounded<string?>();
        private readonly System.Threading.Channels.Channel<string> Outgoing = System.Threading.Channels.Channel.CreateUnbounded<string>();

        public FakePipe()
        {
            Reader = new ChannelReaderText(Incoming.Reader);
            Writer = new ChannelWriterText(Outgoing.Writer);
        }

        public TextReader Reader { get; }

        public TextWriter Writer { get; }

        public void Say(string line) => Incoming.Writer.TryWrite(line);

        public void Close() => Incoming.Writer.TryWrite(null);

        public async Task<string> NextWrittenAsync() =>
            await Outgoing.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        private sealed class ChannelReaderText : TextReader
        {
            private readonly System.Threading.Channels.ChannelReader<string?> Lines;

            public ChannelReaderText(System.Threading.Channels.ChannelReader<string?> lines) => Lines = lines;

            public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) => Lines.ReadAsync(cancellationToken);
        }

        private sealed class ChannelWriterText : TextWriter
        {
            private readonly System.Threading.Channels.ChannelWriter<string> Lines;

            public ChannelWriterText(System.Threading.Channels.ChannelWriter<string> lines) => Lines = lines;

            public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

            public override Task WriteLineAsync(string? value)
            {
                Lines.TryWrite(value ?? string.Empty);
                return Task.CompletedTask;
            }

            public override Task FlushAsync() => Task.CompletedTask;
        }
    }
}

/// <summary>
/// The Pi's <c>clips.*</c> commands, checked and passed to GamingAutomation.
/// </summary>
public class ClipCommandHandlerTests
{
    [Fact]
    public async Task PassesStarWithItsValue()
    {
        var clips = new FakeClipCommands();
        var handler = new ClipCommandHandler(clips, NullLogger<ClipCommandHandler>.Instance);

        var response = await handler.HandleAsync(new AgentCommand("1", AgentCommandNames.ClipsStar, Value: false, ClipId: "Replay 1"), CancellationToken.None);

        Assert.True(response.Ok);
        Assert.Equal(("star", "Replay 1", (bool?)false), Assert.Single(clips.Sent));
    }

    [Theory]
    [InlineData(AgentCommandNames.ClipsUndoName, "undoName")]
    [InlineData(AgentCommandNames.ClipsRetryName, "retryName")]
    public async Task PassesUndoAndRetry(string command, string sent)
    {
        var clips = new FakeClipCommands();
        var handler = new ClipCommandHandler(clips, NullLogger<ClipCommandHandler>.Instance);

        await handler.HandleAsync(new AgentCommand("1", command, ClipId: "Replay 1"), CancellationToken.None);

        Assert.Equal((sent, "Replay 1", (bool?)null), Assert.Single(clips.Sent));
    }

    [Fact]
    public async Task ARefusalComesBackAsClipsUnavailable()
    {
        var clips = new FakeClipCommands { Answer = "Still naming another clip." };
        var handler = new ClipCommandHandler(clips, NullLogger<ClipCommandHandler>.Instance);

        var response = await handler.HandleAsync(new AgentCommand("1", AgentCommandNames.ClipsRetryName, ClipId: "Replay 1"), CancellationToken.None);

        Assert.False(response.Ok);
        Assert.Equal(AgentErrorCodes.ClipsUnavailable, response.Error!.Code);
        Assert.Equal("Still naming another clip.", response.Error.Message);
    }

    [Theory]
    [InlineData(AgentCommandNames.ClipsStar, "Replay 1", null)]
    [InlineData(AgentCommandNames.ClipsUndoName, null, null)]
    [InlineData("clips.delete", "Replay 1", null)]
    public async Task BadCommandsNeverReachGamingAutomation(string command, string? clipId, bool? value)
    {
        var clips = new FakeClipCommands();
        var handler = new ClipCommandHandler(clips, NullLogger<ClipCommandHandler>.Instance);

        var response = await handler.HandleAsync(new AgentCommand("1", command, Value: value, ClipId: clipId), CancellationToken.None);

        Assert.Equal(AgentErrorCodes.BadRequest, response.Error!.Code);
        Assert.Empty(clips.Sent);
    }

    private sealed class FakeClipCommands : IClipCommands
    {
        public List<(string Cmd, string Id, bool? Value)> Sent { get; } = new();

        public string? Answer { get; set; }

        public Task<string?> SendAsync(string cmd, string clipId, bool? value, CancellationToken cancellationToken)
        {
            Sent.Add((cmd, clipId, value));
            return Task.FromResult(Answer);
        }
    }
}
