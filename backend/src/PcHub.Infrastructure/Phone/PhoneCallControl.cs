using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;

namespace PcHub.Infrastructure.Phone;

/// <summary>
/// Answers or declines the ringing call by asking ancs4linux's observer to send the
/// phone the notification's action, over the system bus with <c>busctl</c>. The app's
/// user may call the observer through the <c>ancs4linux</c> group (setup-phone.sh).
/// </summary>
public sealed partial class PhoneCallControl : IPhoneCallControl
{
    private const string BusCtl = "busctl";
    private const string Observer = "ancs4linux.Observer";

    private readonly IPhoneNotificationHub Hub;
    private readonly ICommandRunner Runner;
    private readonly bool IsAvailable;
    private readonly ILogger<PhoneCallControl> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PhoneCallControl"/> class.
    /// </summary>
    /// <param name="hub">The notification hub, which knows the ringing call's phone.</param>
    /// <param name="logger">The logger instance.</param>
    public PhoneCallControl(IPhoneNotificationHub hub, ILogger<PhoneCallControl> logger)
        : this(hub, new CommandRunner(), OperatingSystem.IsLinux(), logger)
    {
    }

    internal PhoneCallControl(IPhoneNotificationHub hub, ICommandRunner runner, bool isAvailable, ILogger<PhoneCallControl> logger)
    {
        Hub = hub;
        Runner = runner;
        IsAvailable = isAvailable;
        Logger = logger;
    }

    /// <inheritdoc />
    public async Task<bool> RespondAsync(uint callId, bool answer, CancellationToken cancellationToken)
    {
        if (Hub.RingingDevice(callId) is not { } device)
        {
            return false;
        }

        if (!IsAvailable)
        {
            throw new PhoneCallException("Calls can only be answered on the Pi.");
        }

        // The bridge passes the path on from the observer; check its shape anyway before
        // it goes on a command line.
        if (!DevicePath().IsMatch(device))
        {
            Logger.LogWarning("Refused to act on a call from an unexpected device path");
            throw new PhoneCallException("The phone's connection looks wrong.");
        }

        var result = await Runner.RunAsync(
            BusCtl,
            ["--system", "call", Observer, "/", Observer, "InvokeDeviceAction", "sub", device, callId.ToString(), answer ? "true" : "false"],
            cancellationToken);

        if (!result.Succeeded)
        {
            Logger.LogWarning("Could not {Action} phone call {Id}: {Error}", answer ? "answer" : "decline", callId, result.Error.Trim());
            throw new PhoneCallException("The phone didn't take it.");
        }

        Logger.LogInformation("Asked the phone to {Action} call {Id}", answer ? "answer" : "decline", callId);
        return true;
    }

    [GeneratedRegex(@"^/org/bluez/hci\d+/dev(_[0-9A-Fa-f]{2}){6}$")]
    private static partial Regex DevicePath();
}
