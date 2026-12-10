using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;
using PcHub.Api.Infrastructure;
using PcHub.Api.Models;
using PcHub.Core.Configuration;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;

namespace PcHub.Api.Controllers;

/// <summary>
/// The PC itself: master volume, the default output, the per-app mixer and the media
/// session, through the agent. Every command runs behind the session gate and maps each
/// failure to its own status code, as <see cref="DiscordController"/> does.
/// </summary>
[ApiController]
[Route("api/pc")]
public class PcController : ControllerBase
{
    private readonly IPcService PcService;
    private readonly IPcStateStream StateStream;
    private readonly ISessionManager SessionManager;
    private readonly DiscordAgentOptions Options;
    private readonly JsonSerializerOptions SerializerOptions;
    private readonly IHostEnvironment Environment;
    private readonly IHostApplicationLifetime Lifetime;
    private readonly ILogger<PcController> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PcController"/> class.
    /// </summary>
    /// <param name="pcService">The PC service.</param>
    /// <param name="stateStream">The live state feed.</param>
    /// <param name="sessionManager">The session manager, for gating access.</param>
    /// <param name="options">The agent link options.</param>
    /// <param name="jsonOptions">MVC's JSON options, so pushed state matches REST responses exactly.</param>
    /// <param name="environment">The host environment.</param>
    /// <param name="lifetime">The application lifetime; event streams end when it starts stopping.</param>
    /// <param name="logger">The logger instance.</param>
    public PcController(
        IPcService pcService,
        IPcStateStream stateStream,
        ISessionManager sessionManager,
        IOptions<DiscordAgentOptions> options,
        IOptions<JsonOptions> jsonOptions,
        IHostEnvironment environment,
        IHostApplicationLifetime lifetime,
        ILogger<PcController> logger)
    {
        PcService = pcService;
        StateStream = stateStream;
        SessionManager = sessionManager;
        Options = options.Value;
        SerializerOptions = jsonOptions.Value.JsonSerializerOptions;
        Environment = environment;
        Lifetime = lifetime;
        Logger = logger;
    }

    /// <summary>
    /// Gets the PC's state: outputs, master volume, what's playing.
    /// </summary>
    /// <returns>The state.</returns>
    [HttpGet("state")]
    [ProducesResponseType<PcStateResponse>(StatusCodes.Status200OK)]
    public IActionResult GetState() => HasSession() ? Ok(PcService.GetState()) : NoSessionResult();

    /// <summary>
    /// Sets the master volume.
    /// </summary>
    /// <param name="value">0–100; values outside are clamped.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPut("audio/volume")]
    public Task<IActionResult> SetVolume([FromQuery, BindRequired] int value, CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.SetVolumeAsync(value, ct), cancellationToken);

    /// <summary>
    /// Mutes or unmutes the PC.
    /// </summary>
    /// <param name="value">True to mute.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPut("audio/mute")]
    public Task<IActionResult> SetMute([FromQuery, BindRequired] bool value, CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.SetMuteAsync(value, ct), cancellationToken);

    /// <summary>
    /// Makes an output the default.
    /// </summary>
    /// <param name="request">The output.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPut("audio/output")]
    public Task<IActionResult> SetOutput([FromBody] PcOutputRequest request, CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.SetOutputAsync(request.DeviceId ?? string.Empty, ct), cancellationToken);

    /// <summary>
    /// Lists the apps on the default output, for the mixer.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The apps.</returns>
    [HttpGet("audio/sessions")]
    [ProducesResponseType<IReadOnlyList<PcAudioSession>>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetSessions(CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.GetSessionsAsync(ct), Ok, cancellationToken);

    /// <summary>
    /// Sets one app's volume.
    /// </summary>
    /// <param name="sessionId">The app.</param>
    /// <param name="value">0–100; values outside are clamped.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPut("audio/sessions/{sessionId}/volume")]
    public Task<IActionResult> SetSessionVolume(string sessionId, [FromQuery, BindRequired] int value, CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.SetSessionVolumeAsync(sessionId, value, ct), cancellationToken);

    /// <summary>
    /// Mutes or unmutes one app.
    /// </summary>
    /// <param name="sessionId">The app.</param>
    /// <param name="value">True to mute.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPut("audio/sessions/{sessionId}/mute")]
    public Task<IActionResult> SetSessionMute(string sessionId, [FromQuery, BindRequired] bool value, CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.SetSessionMuteAsync(sessionId, value, ct), cancellationToken);

    /// <summary>
    /// Toggles play and pause on what's playing.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPost("media/play-pause")]
    public Task<IActionResult> PlayPause(CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.PlayPauseAsync(ct), cancellationToken);

    /// <summary>
    /// Skips forward.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPost("media/next")]
    public Task<IActionResult> Next(CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.NextAsync(ct), cancellationToken);

    /// <summary>
    /// Skips back.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPost("media/previous")]
    public Task<IActionResult> Previous(CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.PreviousAsync(ct), cancellationToken);

    /// <summary>
    /// Turns the PC on with Wake-on-LAN. Works while the PC is off: the Pi sends it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content once the packets are sent.</returns>
    [HttpPost("power/wake")]
    public Task<IActionResult> Wake(CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.WakeAsync(ct), cancellationToken);

    /// <summary>
    /// Locks the PC.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content on success.</returns>
    [HttpPost("power/lock")]
    public Task<IActionResult> Lock(CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.LockAsync(ct), cancellationToken);

    /// <summary>
    /// Restarts the PC.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content once the PC has accepted.</returns>
    [HttpPost("power/restart")]
    public Task<IActionResult> Restart(CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.RestartAsync(ct), cancellationToken);

    /// <summary>
    /// Shuts the PC down.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content once the PC has accepted.</returns>
    [HttpPost("power/shutdown")]
    public Task<IActionResult> ShutDown(CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.ShutDownAsync(ct), cancellationToken);

    /// <summary>
    /// Shuts the PC down, then powers the Pi off.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content; the Pi powers off a few seconds later.</returns>
    [HttpPost("power/goodnight")]
    public Task<IActionResult> Goodnight(CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.GoodnightAsync(ct), cancellationToken);

    /// <summary>
    /// Shows both monitors, or the main one only.
    /// </summary>
    /// <param name="request">The mode.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content once Windows has applied it.</returns>
    [HttpPut("display/mode")]
    public Task<IActionResult> SetDisplayMode([FromBody] PcDisplayModeRequest request, CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.SetDisplayModeAsync(request.Mode ?? string.Empty, ct), cancellationToken);

    /// <summary>
    /// The artwork of what's playing. The URL carries a version that changes with the
    /// picture, so a response can be cached for good.
    /// </summary>
    /// <param name="v">The version from the state's artwork URL.</param>
    /// <returns>The JPEG, or 404 once it has been replaced.</returns>
    [HttpGet("media/artwork")]
    public IActionResult Artwork([FromQuery] string? v)
    {
        if (!HasSession())
        {
            return NoSessionResult();
        }

        var bytes = PcService.GetArtwork(v);
        if (bytes == null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return File(bytes, "image/jpeg");
    }

    /// <summary>
    /// Stars or unstars a clip.
    /// </summary>
    /// <param name="clipId">The clip.</param>
    /// <param name="value">True to star.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content once the file has moved.</returns>
    [HttpPost("clips/{clipId}/star")]
    public Task<IActionResult> StarClip(string clipId, [FromQuery, BindRequired] bool value, CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.StarClipAsync(clipId, value, ct), cancellationToken);

    /// <summary>
    /// Renames a clip back to the name OBS gave it.
    /// </summary>
    /// <param name="clipId">The clip.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content once it's renamed.</returns>
    [HttpPost("clips/{clipId}/undo-name")]
    public Task<IActionResult> UndoClipName(string clipId, CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.UndoClipNameAsync(clipId, ct), cancellationToken);

    /// <summary>
    /// Listens for a clip's name again.
    /// </summary>
    /// <param name="clipId">The clip.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>204 No Content once the PC is listening.</returns>
    [HttpPost("clips/{clipId}/retry-name")]
    public Task<IActionResult> RetryClipName(string clipId, CancellationToken cancellationToken) =>
        ExecuteAsync(ct => PcService.RetryClipNameAsync(clipId, ct), cancellationToken);

    /// <summary>
    /// A clip's thumbnail. Versioned like the artwork, so it can be cached for good.
    /// </summary>
    /// <param name="clipId">The clip.</param>
    /// <param name="v">The version from the state's thumbnail URL.</param>
    /// <returns>The JPEG, or 404 once it has been replaced.</returns>
    [HttpGet("clips/{clipId}/thumbnail")]
    public IActionResult ClipThumbnail(string clipId, [FromQuery] string? v)
    {
        if (!HasSession())
        {
            return NoSessionResult();
        }

        var bytes = PcService.GetClipThumbnail(clipId, v);
        if (bytes == null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return File(bytes, "image/jpeg");
    }

    /// <summary>
    /// The browser's event stream: a WebSocket that receives the whole
    /// <see cref="PcStateResponse"/> as <c>{"type":"state","state":…}</c> on connect and
    /// on every change.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Nothing once upgraded; an error status otherwise.</returns>
    [HttpGet("events")]
    public async Task<IActionResult> Events(CancellationToken cancellationToken)
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest)
        {
            return BadRequest(new ApiErrorResponse { Error = "This endpoint requires a WebSocket." });
        }

        if (!HasSession())
        {
            return NoSessionResult();
        }

        if (!AgentEndpoints.IsAllowedOrigin(Request, Environment))
        {
            Logger.LogWarning("Rejected a PC event stream from origin {Origin}", Request.Headers.Origin.ToString());
            return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse { Error = "Origin not allowed." });
        }

        using var socket = await HttpContext.WebSockets.AcceptWebSocketAsync();
        using var subscription = StateStream.Subscribe();
        using var relay = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Lifetime.ApplicationStopping);
        await AgentEndpoints.RelayAsync(socket, subscription.Updates, SerializerOptions, relay.Token, Logger);
        return new EmptyResult();
    }

    /// <summary>
    /// How loud the PC's music is, for the equalizer behind Bobo: a WebSocket that receives
    /// <c>{"type":"state","state":{"levels":[…]}}</c> (each band 0–100, lowest first) about 30
    /// times a second while Spotify plays on the PC. The screen opens it only while Bobo
    /// grooves.
    /// </summary>
    /// <param name="levels">The levels feed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Nothing once upgraded; an error status otherwise.</returns>
    [HttpGet("levels")]
    public async Task<IActionResult> Levels([FromServices] IPcLevelsStream levels, CancellationToken cancellationToken)
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest)
        {
            return BadRequest(new ApiErrorResponse { Error = "This endpoint requires a WebSocket." });
        }

        if (!HasSession())
        {
            return NoSessionResult();
        }

        if (!AgentEndpoints.IsAllowedOrigin(Request, Environment))
        {
            Logger.LogWarning("Rejected a PC levels stream from origin {Origin}", Request.Headers.Origin.ToString());
            return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse { Error = "Origin not allowed." });
        }

        using var socket = await HttpContext.WebSockets.AcceptWebSocketAsync();
        using var subscription = levels.SubscribeLevels();
        using var relay = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Lifetime.ApplicationStopping);
        await AgentEndpoints.RelayAsync(socket, subscription.Updates, SerializerOptions, relay.Token, Logger);
        return new EmptyResult();
    }

    private async Task<IActionResult> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        Func<T, IActionResult> onSuccess,
        CancellationToken cancellationToken)
    {
        if (!HasSession())
        {
            return NoSessionResult();
        }

        try
        {
            return onSuccess(await operation(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (PcCommandException ex)
        {
            return MapFailure(ex);
        }
    }

    private Task<IActionResult> ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        return ExecuteAsync<object?>(
            async ct =>
            {
                await operation(ct);
                return null;
            },
            _ => NoContent(),
            cancellationToken);
    }

    private IActionResult MapFailure(PcCommandException exception)
    {
        var (status, code) = exception.Kind switch
        {
            PcFailureKind.Disabled => (StatusCodes.Status503ServiceUnavailable, "PC_DISABLED"),
            PcFailureKind.AgentOffline => (StatusCodes.Status503ServiceUnavailable, "PC_AGENT_OFFLINE"),
            PcFailureKind.AgentUnreachable => (StatusCodes.Status503ServiceUnavailable, "PC_UNREACHABLE"),
            PcFailureKind.Timeout => (StatusCodes.Status504GatewayTimeout, "PC_TIMEOUT"),
            PcFailureKind.BadRequest => (StatusCodes.Status400BadRequest, "PC_BAD_REQUEST"),
            PcFailureKind.AudioUnavailable => (StatusCodes.Status409Conflict, "PC_AUDIO_UNAVAILABLE"),
            PcFailureKind.MediaUnavailable => (StatusCodes.Status409Conflict, "PC_MEDIA_UNAVAILABLE"),
            PcFailureKind.NotFound => (StatusCodes.Status404NotFound, "PC_NOT_FOUND"),
            PcFailureKind.DisplayUnavailable => (StatusCodes.Status409Conflict, "PC_DISPLAY_UNAVAILABLE"),
            PcFailureKind.WakeNotConfigured => (StatusCodes.Status503ServiceUnavailable, "PC_WAKE_NOT_CONFIGURED"),
            PcFailureKind.ClipsUnavailable => (StatusCodes.Status409Conflict, "PC_CLIPS_UNAVAILABLE"),
            _ => (StatusCodes.Status502BadGateway, "PC_AGENT_ERROR")
        };

        Logger.LogInformation("PC request failed: {Kind} — {Message}", exception.Kind, exception.Message);
        return StatusCode(status, new ApiErrorResponse { Error = exception.Message, Code = code });
    }

    private bool HasSession() => AgentEndpoints.HasSession(Request, SessionManager, Options.RequireSpotifySession);

    private IActionResult NoSessionResult() => Unauthorized(new ApiErrorResponse { Error = "No active session." });
}
