using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PcHub.Core.Configuration;
using PcHub.Core.Interfaces;
using PcHub.Infrastructure.Discord;
using PcHub.Infrastructure.Pc;
using PcHub.Infrastructure.Phone;
using PcHub.Infrastructure.Services;
using PcHub.Infrastructure.Session;
using PcHub.Infrastructure.Settings;
using PcHub.Infrastructure.Voice;

namespace PcHub.Infrastructure;

/// <summary>
/// Extension methods for registering infrastructure services in the DI container.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds infrastructure services (Spotify auth, session management, durable token storage)
    /// to the service collection.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Bind and validate configuration. A missing ClientId used to produce a broken
        // authorize URL and a baffling Spotify error page; now it fails at startup.
        services.AddOptions<SpotifyOptions>()
            .Bind(configuration.GetSection(SpotifyOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<SessionSettings>()
            .Bind(configuration.GetSection(SessionSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var sessionOptions = configuration.GetSection(SessionSettings.SectionName).Get<SessionSettings>()
            ?? new SessionSettings();

        // The key ring must be persisted next to the token store. Without it the store
        // cannot be decrypted after a restart, which is precisely the case it exists for.
        SessionPaths.CreateRestrictedDirectory(SessionPaths.ResolveDataDirectory(sessionOptions));

        // The application name keeps the project's original name on purpose: the saved
        // Spotify session is encrypted under it, and renaming it would log the hub out.
        services.AddDataProtection()
            .PersistKeysToFileSystem(
                SessionPaths.CreateRestrictedDirectory(SessionPaths.ResolveKeyRingDirectory(sessionOptions)))
            .SetApplicationName("SpotifyController");

        services.AddMemoryCache();

        services.AddSingleton<IPersistentTokenStore, FilePersistentTokenStore>();

        // One instance serving three roles: the session store, the startup hook that
        // rehydrates it from disk, and the shutdown hook that flushes it back.
        services.AddSingleton<InMemorySessionManager>();
        services.AddSingleton<ISessionManager>(provider => provider.GetRequiredService<InMemorySessionManager>());
        services.AddHostedService(provider => provider.GetRequiredService<InMemorySessionManager>());

        // Typed HttpClients. The resilience handler absorbs the transient Spotify failures
        // that would otherwise surface in session-handling code.
        services.AddHttpClient<ISpotifyAuthService, SpotifyAuthService>()
            .AddStandardResilienceHandler();

        services.AddHttpClient<ISpotifyPlaybackService, SpotifyPlaybackService>()
            .AddStandardResilienceHandler();

        services.AddHttpClient<ISpotifyPlaylistService, SpotifyPlaylistService>()
            .AddStandardResilienceHandler();

        services.AddHttpClient<ISpotifyCatalogService, SpotifyCatalogService>()
            .AddStandardResilienceHandler();

        // Weather for the home screen. Off until a location is configured.
        services.AddOptions<WeatherOptions>()
            .Bind(configuration.GetSection(WeatherOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient<IWeatherService, OpenMeteoWeatherService>()
            .AddStandardResilienceHandler();

        // iPhone notifications relayed over Bluetooth. Always registered, so the bridge's
        // posts get an honest "disabled" instead of a 404.
        services.AddOptions<PhoneOptions>()
            .Bind(configuration.GetSection(PhoneOptions.SectionName));
        services.AddSingleton<IContactPhotoStore, ContactPhotoStore>();
        services.AddSingleton<IPhoneNotificationHub, PhoneNotificationHub>();
        services.AddSingleton<IPhotoUploadLinks, PhotoUploadLinks>();
        services.AddSingleton<IPhonePairing, PhonePairing>();
        services.AddSingleton<IPhoneCallControl, PhoneCallControl>();

        // The hub's own settings (theme, tiles), in the data folder.
        services.AddSingleton<IHubSettingsStore, FileHubSettingsStore>();

        // Discord call control. Always registered, so the endpoints can answer honestly
        // ("disabled") instead of 404; the options are only validated when enabled.
        services.AddOptions<DiscordAgentOptions>()
            .Bind(configuration.GetSection(DiscordAgentOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // One store and one link: the agent connection is a single shared resource,
        // carrying both Discord and the PC's own state.
        services.AddSingleton<AgentStateStore>();
        services.AddSingleton<IDiscordStateStream>(provider => provider.GetRequiredService<AgentStateStore>());
        services.AddSingleton<DiscordAgentLink>();
        services.AddSingleton<IDiscordAgentLink>(provider => provider.GetRequiredService<DiscordAgentLink>());
        services.AddSingleton<IAgentCommandSender>(provider => provider.GetRequiredService<DiscordAgentLink>());
        services.AddSingleton<IDiscordService, DiscordService>();

        // The PC itself (audio, media) rides the same agent link and store.
        services.AddOptions<PcOptions>()
            .Bind(configuration.GetSection(PcOptions.SectionName));
        services.AddSingleton<IWakeOnLan, WakeOnLan>();
        services.AddSingleton<IHubPower, HubPower>();
        services.AddSingleton<IPcStateStream>(provider => provider.GetRequiredService<AgentStateStore>());
        services.AddSingleton<IPcLevelsStream>(provider => provider.GetRequiredService<AgentStateStore>());
        services.AddSingleton<IPcService, PcService>();

        // The phone's ding and ringtone, played on the PC through the agent.
        services.AddHostedService<PhoneSoundForwarder>();

        // Tells the PC to send its music levels while a screen watches them.
        services.AddHostedService<PcLevelsWatcher>();

        // Talking to Bobo: the PC hears and transcribes, the Pi understands and acts.
        services.AddSingleton<IHubSpotifyToken, HubSpotifyToken>();
        services.AddSingleton<VoiceHistory>();
        services.AddScoped<VoiceCommandRunner>();
        services.AddHostedService<BoboVoiceService>();

        return services;
    }
}
