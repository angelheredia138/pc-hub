using System.Diagnostics;
using Microsoft.Extensions.Options;
using PcHubAgent.Configuration;
using PcHubAgent.Models;

namespace PcHubAgent.Voice;

/// <summary>
/// Executes the Pi's <c>voice.setEnabled</c> and <c>apps.open</c>.
/// </summary>
public sealed class VoiceCommandHandler
{
    private readonly IVoiceControl Voice;
    private readonly IAppLauncher Launcher;
    private readonly VoiceOptions Options;
    private readonly ILogger<VoiceCommandHandler> Logger;
    private readonly IBoboSpeaker Speaker;

    /// <summary>
    /// Initializes a new instance of the <see cref="VoiceCommandHandler"/> class.
    /// </summary>
    /// <param name="voice">Listening for "Bobo".</param>
    /// <param name="launcher">Starts allowlisted apps and sites.</param>
    /// <param name="options">The allowlist.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="speaker">Bobo's voice; none: he can't speak.</param>
    public VoiceCommandHandler(IVoiceControl voice, IAppLauncher launcher, IOptions<VoiceOptions> options, ILogger<VoiceCommandHandler> logger, IBoboSpeaker? speaker = null)
    {
        Voice = voice;
        Launcher = launcher;
        Options = options.Value;
        Logger = logger;
        Speaker = speaker ?? NoSpeaker.Instance;
    }

    /// <summary>
    /// Whether a command is one of this handler's.
    /// </summary>
    /// <param name="cmd">The command name.</param>
    /// <returns>True for <c>voice.setEnabled</c>, <c>voice.listen</c> and <c>apps.open</c>.</returns>
    public static bool Handles(string cmd) =>
        cmd is AgentCommandNames.VoiceSetEnabled or AgentCommandNames.VoiceListen or AgentCommandNames.VoiceSay or AgentCommandNames.AppsOpen
            or AgentCommandNames.AppsClose or AgentCommandNames.BrowserCloseTab;

    /// <summary>
    /// Executes a command.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>The response.</returns>
    public ResponseMessage Handle(AgentCommand command)
    {
        if (command.Cmd == AgentCommandNames.VoiceSetEnabled)
        {
            if (command.Value == null)
            {
                return Fail(command, AgentErrorCodes.BadRequest, "voice.setEnabled requires a value.");
            }

            Voice.SetEnabled(command.Value.Value);
            return new ResponseMessage(command.Id, true);
        }

        if (command.Cmd == AgentCommandNames.VoiceSay)
        {
            if (string.IsNullOrWhiteSpace(command.Text) || command.Text.Length > 500)
            {
                return Fail(command, AgentErrorCodes.BadRequest, "voice.say requires text.");
            }

            if (!Speaker.IsAvailable)
            {
                return Fail(command, AgentErrorCodes.SpeechUnavailable, "Bobo's voice isn't installed or is off.");
            }

            Speaker.Say(command.Text);
            return new ResponseMessage(command.Id, true);
        }

        if (command.Cmd == AgentCommandNames.VoiceListen)
        {
            if (string.IsNullOrWhiteSpace(command.Mode) || command.Mode.Length > 64)
            {
                return Fail(command, AgentErrorCodes.BadRequest, "voice.listen requires an id.");
            }

            return Voice.ListenOnce(command.Mode)
                ? new ResponseMessage(command.Id, true)
                : Fail(command, AgentErrorCodes.Internal, "The mic isn't listening.");
        }

        if (command.Cmd == AgentCommandNames.BrowserCloseTab)
        {
            return Launcher.CloseBrowserTab()
                ? new ResponseMessage(command.Id, true)
                : Fail(command, AgentErrorCodes.NotFound, "No browser is in front.");
        }

        // apps.open / apps.close: the key picks an entry; nothing from the Pi is ever run itself.
        if (string.IsNullOrWhiteSpace(command.Mode) || !Options.Apps.TryGetValue(command.Mode, out var app))
        {
            return Fail(command, AgentErrorCodes.NotFound, $"\"{command.Mode}\" isn't in the agent's app list.");
        }

        if (command.Cmd == AgentCommandNames.AppsClose)
        {
            // A site has no program of its own: its tab, if a browser is in front.
            var isSite = string.IsNullOrWhiteSpace(app.Path) && string.IsNullOrWhiteSpace(app.Process)
                && app.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase);
            var closed = isSite ? (Launcher.CloseBrowserTab() ? 1 : 0) : Launcher.Close(app);
            Logger.LogInformation("Closed {App} for Bobo ({Count})", command.Mode, closed);
            return closed > 0
                ? new ResponseMessage(command.Id, true)
                : Fail(command, AgentErrorCodes.NotFound, isSite ? "No browser is in front." : $"{command.Mode} isn't running.");
        }

        try
        {
            Launcher.Open(app);
            Logger.LogInformation("Opened {App} for Bobo", command.Mode);
            return new ResponseMessage(command.Id, true);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            Logger.LogWarning("Couldn't open {App}: {Message}", command.Mode, ex.Message);
            return Fail(command, AgentErrorCodes.Internal, $"Couldn't open {command.Mode}: {ex.Message}");
        }
    }

    private static ResponseMessage Fail(AgentCommand command, string code, string message) =>
        new(command.Id, false, new AgentError(code, message));
}

/// <summary>
/// Starts an allowlisted app or opens a site.
/// </summary>
public interface IAppLauncher
{
    /// <summary>
    /// Opens it.
    /// </summary>
    /// <param name="app">The allowlist entry.</param>
    void Open(VoiceApp app);

    /// <summary>
    /// Closes it: asks its windows to close, and ends what's still running a few seconds later.
    /// </summary>
    /// <param name="app">The allowlist entry.</param>
    /// <returns>How many of its processes were running.</returns>
    int Close(VoiceApp app);

    /// <summary>
    /// Presses Ctrl+W, only when the window in front belongs to a browser.
    /// </summary>
    /// <returns>False when no browser is in front (nothing was pressed).</returns>
    bool CloseBrowserTab();
}

/// <summary>
/// <see cref="IAppLauncher"/> through the Windows shell: a program with its arguments, or a
/// web address in the default browser.
/// </summary>
public sealed class ShellAppLauncher(ILogger<ShellAppLauncher> logger) : IAppLauncher
{
    /// <inheritdoc />
    public void Open(VoiceApp app)
    {
        var target = string.IsNullOrWhiteSpace(app.Path) ? app.Url : app.Path;
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new InvalidOperationException("The entry has neither a path nor a URL.");
        }

        if (!string.IsNullOrWhiteSpace(app.Path) && !File.Exists(app.Path))
        {
            throw new FileNotFoundException("The program doesn't exist.", app.Path);
        }

        using var process = Process.Start(new ProcessStartInfo(target)
        {
            Arguments = string.IsNullOrWhiteSpace(app.Path) ? string.Empty : app.Arguments,
            UseShellExecute = true
        });

        if (!string.IsNullOrWhiteSpace(app.RiotProduct))
        {
            var games = app.Process.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            RiotPlay.InBackground(app.RiotProduct.Trim(), games, message => logger.LogInformation("Bobo: {Message}", message));
        }
    }

    /// <summary>The browsers "close this tab" works in.</summary>
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "firefox", "chrome", "msedge", "brave", "opera", "opera_gx", "vivaldi"
    };

    /// <inheritdoc />
    public int Close(VoiceApp app)
    {
        var names = (string.IsNullOrWhiteSpace(app.Process)
                ? new[] { System.IO.Path.GetFileNameWithoutExtension(app.Path) }
                : app.Process.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(n => n.Length > 0)
            .Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n)
            .ToList();
        var running = names.SelectMany(Process.GetProcessesByName).ToList();
        if (running.Count == 0)
        {
            // Only its launcher left (the Riot Client without Valorant): it isn't open.
            return 0;
        }

        running.AddRange(app.AlsoClose.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(Process.GetProcessesByName));

        // Politely first, so a browser keeps its session and a game can save.
        foreach (var process in running)
        {
            try
            {
                process.CloseMainWindow();
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }

        var count = running.Count;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            foreach (var process in running)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Gone, or not ours to end (an elevated game).
                }
                finally
                {
                    process.Dispose();
                }
            }
        });
        return count;
    }

    /// <inheritdoc />
    public bool CloseBrowserTab()
    {
        var window = NativeMethods.GetForegroundWindow();
        if (window == IntPtr.Zero || NativeMethods.GetWindowThreadProcessId(window, out var pid) == 0)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById((int)pid);
            if (!Browsers.Contains(process.ProcessName))
            {
                return false;
            }
        }
        catch (ArgumentException)
        {
            return false;
        }

        NativeMethods.keybd_event(NativeMethods.VkControl, 0, 0, UIntPtr.Zero);
        NativeMethods.keybd_event(NativeMethods.VkW, 0, 0, UIntPtr.Zero);
        NativeMethods.keybd_event(NativeMethods.VkW, 0, NativeMethods.KeyUp, UIntPtr.Zero);
        NativeMethods.keybd_event(NativeMethods.VkControl, 0, NativeMethods.KeyUp, UIntPtr.Zero);
        return true;
    }

    private static class NativeMethods
    {
        public const byte VkControl = 0x11;
        public const byte VkW = 0x57;
        public const uint KeyUp = 0x0002;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    }
}

/// <summary>An <see cref="IBoboSpeaker"/> that can't speak.</summary>
internal sealed class NoSpeaker : IBoboSpeaker
{
    /// <summary>The one instance.</summary>
    public static readonly NoSpeaker Instance = new();

    /// <inheritdoc />
    public bool IsAvailable => false;

    /// <inheritdoc />
    public void Say(string text, Action<bool>? done = null) => done?.Invoke(false);
}
