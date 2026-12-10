using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using PcHub.Api.Models;
using PcHub.Api.Session;
using PcHub.Core.Configuration;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;

namespace PcHub.Api.Controllers;

/// <summary>
/// iPhone notifications and battery level: the bridge on the Pi posts them in, and every
/// open screen receives them over a WebSocket.
/// <para>
/// Two different doors. Posting is open only to the Pi itself (loopback), since Kestrel
/// listens on every interface and anything else on the LAN could otherwise put words on
/// the screen. Reading is behind the Spotify login, since these are private texts.
/// </para>
/// </summary>
[ApiController]
[Route("api/phone")]
public class PhoneController : ControllerBase
{
    private readonly IPhoneNotificationHub Hub;
    private readonly ISessionManager SessionManager;
    private readonly PhoneOptions Options;
    private readonly JsonSerializerOptions SerializerOptions;
    private readonly IHostEnvironment Environment;
    private readonly IHostApplicationLifetime Lifetime;
    private readonly ILogger<PhoneController> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhoneController"/> class.
    /// </summary>
    /// <param name="hub">The notification hub.</param>
    /// <param name="sessionManager">The session manager, for gating the stream.</param>
    /// <param name="options">The phone options.</param>
    /// <param name="jsonOptions">MVC's JSON options, so streamed events match REST responses.</param>
    /// <param name="environment">The host environment.</param>
    /// <param name="lifetime">The application lifetime; open streams end when it starts stopping.</param>
    /// <param name="logger">The logger instance.</param>
    public PhoneController(
        IPhoneNotificationHub hub,
        ISessionManager sessionManager,
        IOptions<PhoneOptions> options,
        IOptions<JsonOptions> jsonOptions,
        IHostEnvironment environment,
        IHostApplicationLifetime lifetime,
        ILogger<PhoneController> logger)
    {
        Hub = hub;
        SessionManager = sessionManager;
        Options = options.Value;
        SerializerOptions = jsonOptions.Value.JsonSerializerOptions;
        Environment = environment;
        Lifetime = lifetime;
        Logger = logger;
    }

    /// <summary>
    /// A notification arrived on the phone. Loopback only.
    /// </summary>
    /// <returns>204, whether shown or filtered out; 403 off the Pi; 503 when disabled.</returns>
    [HttpPost("notifications")]
    public IActionResult Post([FromBody] PhoneNotificationRequest request)
    {
        if (Gate() is { } refused)
        {
            return refused;
        }

        Hub.Show(request);
        return NoContent();
    }

    /// <summary>
    /// The phone dismissed a notification (read or cleared there). Loopback only.
    /// </summary>
    /// <returns>204; 403 off the Pi; 503 when disabled.</returns>
    [HttpPost("notifications/{id}/dismiss")]
    public IActionResult Dismiss(uint id)
    {
        if (Gate() is { } refused)
        {
            return refused;
        }

        Hub.Dismiss(id);
        return NoContent();
    }

    /// <summary>
    /// The phone's battery level, as BlueZ reports it. Loopback only.
    /// </summary>
    /// <returns>204; 403 off the Pi; 503 when disabled.</returns>
    [HttpPost("battery")]
    public IActionResult Battery([FromBody] PhoneBatteryRequest request)
    {
        if (Gate() is { } refused)
        {
            return refused;
        }

        Hub.SetBattery(request.Percentage);
        return NoContent();
    }

    /// <summary>
    /// Empties the Pi's missed-texts list. They stay unread on the phone. Behind the login,
    /// like the texts themselves.
    /// </summary>
    /// <returns>204; 401 without a session.</returns>
    [HttpPost("missed/clear")]
    public IActionResult ClearMissed()
    {
        if (!HasSession())
        {
            return Unauthorized(new ApiErrorResponse { Error = "No active session." });
        }

        Hub.ClearMissed();
        return NoContent();
    }

    /// <summary>
    /// Answers the call ringing on the phone. The call takes place on the phone itself.
    /// Behind the login.
    /// </summary>
    /// <returns>204; 401 without a session; 404 when that call isn't ringing; 503 when the phone couldn't be told.</returns>
    [HttpPost("calls/{id}/answer")]
    public Task<IActionResult> AnswerCall(uint id, [FromServices] IPhoneCallControl calls, CancellationToken cancellationToken) =>
        RespondToCall(id, answer: true, calls, cancellationToken);

    /// <summary>
    /// Declines the call ringing on the phone. Behind the login.
    /// </summary>
    /// <returns>204; 401 without a session; 404 when that call isn't ringing; 503 when the phone couldn't be told.</returns>
    [HttpPost("calls/{id}/decline")]
    public Task<IActionResult> DeclineCall(uint id, [FromServices] IPhoneCallControl calls, CancellationToken cancellationToken) =>
        RespondToCall(id, answer: false, calls, cancellationToken);

    /// <summary>
    /// A contact photo named in a notification's <c>photoUrl</c>. Behind the login, like
    /// the texts themselves.
    /// </summary>
    /// <returns>The image; 401 without a session; 404 for anything not in the manifest.</returns>
    [HttpGet("contacts/{fileName}")]
    public IActionResult ContactPhoto(string fileName, [FromServices] IContactPhotoStore photos)
    {
        if (!HasSession())
        {
            return Unauthorized(new ApiErrorResponse { Error = "No active session." });
        }

        if (photos.Resolve(fileName) is not { } photo)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, max-age=3600";
        return PhysicalFile(photo.Path, photo.ContentType);
    }

    /// <summary>
    /// The browser's event stream: a WebSocket that receives each
    /// <see cref="PhoneEvent"/> as it happens. Popups are not replayed on connect; the
    /// first event is the current missed-texts list.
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
            return Unauthorized(new ApiErrorResponse { Error = "No active session." });
        }

        if (!IsAllowedOrigin())
        {
            Logger.LogWarning("Rejected a phone event stream from origin {Origin}", Request.Headers.Origin.ToString());
            return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse { Error = "Origin not allowed." });
        }

        using var socket = await HttpContext.WebSockets.AcceptWebSocketAsync();
        using var subscription = Hub.Subscribe();
        using var relay = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Lifetime.ApplicationStopping);

        var receive = WaitForCloseAsync(socket, relay.Token);
        var send = RelayAsync(socket, subscription, relay.Token);

        await Task.WhenAny(receive, send);
        await relay.CancelAsync();

        try
        {
            await Task.WhenAll(receive, send);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // The browser went away; nothing to report.
        }

        await TryCloseAsync(socket);
        return new EmptyResult();
    }

    private async Task<IActionResult> RespondToCall(uint id, bool answer, IPhoneCallControl calls, CancellationToken cancellationToken)
    {
        if (!HasSession())
        {
            return Unauthorized(new ApiErrorResponse { Error = "No active session." });
        }

        try
        {
            return await calls.RespondAsync(id, answer, cancellationToken)
                ? NoContent()
                : NotFound(new ApiErrorResponse { Error = "That call isn't ringing any more." });
        }
        catch (PhoneCallException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ApiErrorResponse { Error = ex.Message });
        }
    }

    /// <summary>
    /// Refuses a bridge request that is not allowed: phone notifications disabled, or the
    /// caller is not the Pi itself.
    /// </summary>
    private IActionResult? Gate()
    {
        if (!Options.Enabled)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ApiErrorResponse { Error = "Phone notifications are disabled.", Code = "PHONE_DISABLED" });
        }

        var remote = HttpContext.Connection.RemoteIpAddress;
        if (remote is null || !IPAddress.IsLoopback(remote))
        {
            Logger.LogWarning("Refused a phone notification post from {RemoteAddress}", remote);
            return StatusCode(StatusCodes.Status403Forbidden,
                new ApiErrorResponse { Error = "Only the Pi itself may post phone notifications." });
        }

        return null;
    }

    private bool HasSession()
    {
        if (!Options.RequireSpotifySession)
        {
            return true;
        }

        var sessionId = SessionCookies.Read(Request);
        return sessionId != null && SessionManager.GetTokens(sessionId) != null;
    }

    /// <summary>
    /// Blocks cross-site pages from opening the stream, as the Discord stream does.
    /// </summary>
    private bool IsAllowedOrigin()
    {
        var origin = Request.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(origin))
        {
            return true;
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri))
        {
            return false;
        }

        if (string.Equals(originUri.Authority, Request.Host.Value, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Environment.IsDevelopment()
               && originUri.Authority is "127.0.0.1:5173" or "localhost:5173";
    }

    private async Task RelayAsync(WebSocket socket, IPhoneEventSubscription subscription, CancellationToken cancellationToken)
    {
        await foreach (var phoneEvent in subscription.Events.ReadAllAsync(cancellationToken))
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(phoneEvent, SerializerOptions);
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
        }
    }

    /// <summary>
    /// Reads and discards until the browser closes; the stream is one-way.
    /// </summary>
    private static async Task WaitForCloseAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[1024];
        while (socket.State == WebSocketState.Open)
        {
            var result = await socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }
        }
    }

    private async Task TryCloseAsync(WebSocket socket)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closing", timeout.Token);
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Could not close the phone event stream cleanly");
        }
    }
}
