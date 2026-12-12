using PcHubAgent.Audio;
using PcHubAgent;
using PcHubAgent.Auth;
using PcHubAgent.Configuration;
using PcHubAgent.Local;
using PcHubAgent.Logging;
using PcHubAgent.Pc;
using PcHubAgent.Rpc;
using PcHubAgent.State;
using PcHubAgent.Transport;
using PcHubAgent.Voice;
using Microsoft.AspNetCore.DataProtection;

// The logon task starts the agent with an arbitrary working directory, so configuration
// must be found next to the binary rather than in the current directory.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

// Secrets (client secret, Pi link token) live in a gitignored local file.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

builder.Services.AddOptions<DiscordAppOptions>()
    .Bind(builder.Configuration.GetSection(DiscordAppOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<PiLinkOptions>()
    .Bind(builder.Configuration.GetSection(PiLinkOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<AgentStorageOptions>()
    .Bind(builder.Configuration.GetSection(AgentStorageOptions.SectionName));

var storage = builder.Configuration.GetSection(AgentStorageOptions.SectionName).Get<AgentStorageOptions>()
    ?? new AgentStorageOptions();
var dataDirectory = storage.ResolveDataDirectory();

builder.Logging.AddProvider(new FileLoggerProvider(Path.Combine(dataDirectory, "logs")));

// Keys encrypted with DPAPI: the token store is readable only by this Windows user,
// which is also the only user whose Discord pipe the agent can open. The application name
// keeps the agent's original name on purpose: the stored Discord grant is encrypted under
// it, and renaming it would mean authorizing again.
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(Directory.CreateDirectory(Path.Combine(dataDirectory, "keys")))
    .ProtectKeysWithDpapi()
    .SetApplicationName("DiscordAgent");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<DiscordPipeLocator>();
builder.Services.AddSingleton<DiscordConnector>();
builder.Services.AddSingleton<TokenStore>();
builder.Services.AddSingleton<DiscordAuthenticator>();
builder.Services.AddHttpClient<DiscordOAuthClient>();

if (args.Contains("--authorize", StringComparer.OrdinalIgnoreCase))
{
    using var authorizeHost = builder.Build();
    return await AuthorizeCommand.RunAsync(authorizeHost.Services, CancellationToken.None);
}

if (args.Contains("--hear-levels", StringComparer.OrdinalIgnoreCase))
{
    return await HearLevelsCommand.RunAsync(args);
}

if (args.Contains("--hear-bobo", StringComparer.OrdinalIgnoreCase))
{
    return await HearBoboCommand.RunAsync(args);
}

if (args.Contains("--list-outputs", StringComparer.OrdinalIgnoreCase))
{
    builder.Services.AddOptions<AudioOptions>()
        .Bind(builder.Configuration.GetSection(AudioOptions.SectionName));
    builder.Services.AddOptions<DisplayOptions>()
        .Bind(builder.Configuration.GetSection(DisplayOptions.SectionName));
    using var listHost = builder.Build();
    return await ListOutputsCommand.RunAsync(listHost.Services);
}

var channelFlag =Array.FindIndex(args, a => a.Equals("--channel", StringComparison.OrdinalIgnoreCase));
if (channelFlag >= 0 && channelFlag + 1 < args.Length)
{
    using var channelHost = builder.Build();
    return await ChannelCommand.RunAsync(channelHost.Services, args[channelFlag + 1], CancellationToken.None);
}

var callFlag = Array.FindIndex(args, a => a.Equals("--call", StringComparison.OrdinalIgnoreCase));
if (callFlag >= 0 && callFlag + 1 < args.Length)
{
    using var callHost = builder.Build();
    return await CallCommand.RunAsync(callHost.Services, args[callFlag + 1], CancellationToken.None);
}

// One agent per Windows session. Two would race for Discord's 2-per-minute connection
// budget and fight over the voice-settings lock.
using var singleInstance = new Mutex(initiallyOwned: true, @"Local\PcHubAgent", out var isOnlyInstance);
if (!isOnlyInstance)
{
    Console.Error.WriteLine("PcHubAgent is already running in this session.");
    return 1;
}

builder.Services.AddOptions<AudioOptions>()
    .Bind(builder.Configuration.GetSection(AudioOptions.SectionName));
builder.Services.AddOptions<DisplayOptions>()
    .Bind(builder.Configuration.GetSection(DisplayOptions.SectionName));
builder.Services.AddOptions<SoundOptions>()
    .Bind(builder.Configuration.GetSection(SoundOptions.SectionName));
builder.Services.AddOptions<LevelsOptions>()
    .Bind(builder.Configuration.GetSection(LevelsOptions.SectionName));
builder.Services.AddOptions<VoiceOptions>()
    .Bind(builder.Configuration.GetSection(VoiceOptions.SectionName));

builder.Services.AddSingleton<AgentEventBus>();
builder.Services.AddSingleton<IAgentEventSink>(provider => provider.GetRequiredService<AgentEventBus>());

// One seq and one lock across Discord, audio and media; see AgentSequence.
builder.Services.AddSingleton<AgentSequence>();
builder.Services.AddSingleton(provider => new CallStateTracker(
    provider.GetRequiredService<IAgentEventSink>(),
    provider.GetRequiredService<AgentSequence>()));
builder.Services.AddSingleton<PcStateTracker>();
builder.Services.AddSingleton<AgentSnapshot>();

// The PC itself: master volume, outputs and mixer; what's playing in any app; power;
// the second monitor.
builder.Services.AddSingleton<CoreAudioService>();
builder.Services.AddSingleton<IAudioControl>(provider => provider.GetRequiredService<CoreAudioService>());
builder.Services.AddHostedService(provider => provider.GetRequiredService<CoreAudioService>());
builder.Services.AddSingleton<MediaSessionService>();
builder.Services.AddSingleton<IMediaControl>(provider => provider.GetRequiredService<MediaSessionService>());
builder.Services.AddHostedService(provider => provider.GetRequiredService<MediaSessionService>());
builder.Services.AddSingleton<LevelsService>();
builder.Services.AddSingleton<ILevelsWatch>(provider => provider.GetRequiredService<LevelsService>());
builder.Services.AddHostedService(provider => provider.GetRequiredService<LevelsService>());
builder.Services.AddSingleton<IPowerControl, WindowsPower>();
builder.Services.AddSingleton<DisplayService>();
builder.Services.AddSingleton<IDisplayControl>(provider => provider.GetRequiredService<DisplayService>());
builder.Services.AddHostedService(provider => provider.GetRequiredService<DisplayService>());
builder.Services.AddSingleton<ISoundControl, SoundService>();
builder.Services.AddSingleton<PcCommandHandler>();
builder.Services.AddSingleton<ClipCommandHandler>();

builder.Services.AddSingleton<KnownCallChannels>();
builder.Services.AddSingleton<IDiscordAudioSessions, CoreAudioDiscordSessions>();
builder.Services.AddSingleton<RingSilencer>();
builder.Services.AddSingleton<DiscordSessionService>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<DiscordSessionService>());
builder.Services.AddSingleton<AgentCommandHandler>();
builder.Services.AddHostedService<PiLink>();

// A local pipe for GamingAutomation: its clips for the hub (thumbnails, star, retry,
// undo), and Discord held muted while a clip's name is spoken.
builder.Services.AddSingleton<ISelfMute, DiscordSelfMute>();
builder.Services.AddSingleton<SelfMuteHold>();
builder.Services.AddSingleton<IClipThumbnails, WindowsClipThumbnails>();
builder.Services.AddSingleton(provider => new ClipBoard(
    provider.GetRequiredService<PcStateTracker>(),
    provider.GetRequiredService<IClipThumbnails>(),
    provider.GetRequiredService<ILogger<ClipBoard>>()));
builder.Services.AddSingleton<ClipLink>();
builder.Services.AddSingleton<IClipCommands>(provider => provider.GetRequiredService<ClipLink>());
builder.Services.AddHostedService<LocalBridge>();

// Bobo's ears: the wake word on the headset mic, Whisper for the command, and the
// allowlist of apps and sites "open …" may start.
builder.Services.AddSingleton<VoiceListener>();
builder.Services.AddSingleton<IVoiceControl>(provider => provider.GetRequiredService<VoiceListener>());
builder.Services.AddHostedService(provider => provider.GetRequiredService<VoiceListener>());
builder.Services.AddSingleton<IAppLauncher, ShellAppLauncher>();
builder.Services.AddSingleton<IBoboSpeaker, BoboSpeaker>();
builder.Services.AddSingleton<VoiceCommandHandler>();

using var host = builder.Build();
await host.RunAsync();
return 0;
