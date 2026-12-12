using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Photino.NET;

namespace CalendarPadding.Window;

public static class SettingsWindow
{
    public static int Run(Func<string, Task<string>> onMessage, bool selfTest) =>
        Run((text, _) => onMessage(text), selfTest);

    // The token passed to onMessage is cancelled when the window closes.
    public static int Run(Func<string, CancellationToken, Task<string>> onMessage, bool selfTest) =>
        Run(onMessage, () => false, selfTest);

    // While hasUnsavedChanges is true, closing the window asks the page first. A second close while the page is asking closes it.
    public static int Run(Func<string, CancellationToken, Task<string>> onMessage, Func<bool> hasUnsavedChanges, bool selfTest)
    {
        if (!OperatingSystem.IsWindows())
        {
            return RunWindow(onMessage, hasUnsavedChanges, selfTest);
        }
        var exitCode = Constants.ExitFailed;
        var thread = new Thread(() => Volatile.Write(ref exitCode, RunWindow(onMessage, hasUnsavedChanges, selfTest)))
        {
            Name = WindowConstants.ThreadName,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return Volatile.Read(ref exitCode);
    }

    // On Linux without DISPLAY or WAYLAND_DISPLAY there is no screen for the window: the words to print instead. Else null.
    internal static string? NoScreenMessage(bool isLinux, Func<string, string?> getEnv) =>
        isLinux && string.IsNullOrEmpty(getEnv(WindowConstants.DisplayEnv)) && string.IsNullOrEmpty(getEnv(WindowConstants.WaylandDisplayEnv))
            ? WindowConstants.NoScreen
            : null;

    private static int RunWindow(Func<string, CancellationToken, Task<string>> onMessage, Func<bool> hasUnsavedChanges, bool selfTest)
    {
        var exitCode = Constants.ExitFailed;
        var closing = new CancellationTokenSource();
        var closingToken = closing.Token;
        var asking = 0;
        try
        {
            var assembly = typeof(SettingsWindow).Assembly;
            var scheme = OperatingSystem.IsWindows() ? WindowConstants.SchemeWindows : WindowConstants.SchemeDefault;
            var window = new PhotinoWindow { LogVerbosity = 0 }
                .SetTitle(WindowConstants.WindowTitle)
                .SetSize(WindowConstants.WindowWidth, WindowConstants.WindowHeight)
                .Center();

            using var iconFile = WindowIcon.Create(assembly, Console.Error);
            if (iconFile?.Path is { } icon)
            {
                window.SetIconFile(icon);
            }

            window.RegisterWindowCreatedHandler((sender, _) => FitToScreen((PhotinoWindow)sender!));

            window.RegisterWindowClosingHandler((sender, _) =>
            {
                if (!hasUnsavedChanges() || Interlocked.Exchange(ref asking, 1) == 1)
                {
                    return false;
                }
                ((PhotinoWindow)sender!).SendWebMessage(WindowConstants.CloseRequestedMessage);
                return true;
            });

            window.RegisterCustomSchemeHandler(scheme, (object _, string _, string url, out string contentType) =>
                OpenResource(assembly, url, out contentType));

            window.RegisterWebMessageReceivedHandler((sender, text) =>
            {
                var target = (PhotinoWindow)sender!;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var type = ReadType(text);
                        if (type == WindowConstants.MessageTypeDirty)
                        {
                            Volatile.Write(ref asking, 0);
                        }
                        var reply = await onMessage(text, closingToken);
                        target.Invoke(() => target.SendWebMessage(reply));
                        if (type == WindowConstants.MessageTypeClose)
                        {
                            target.Invoke(target.Close);
                        }
                        if (selfTest && type == WindowConstants.MessageTypeDone)
                        {
                            Volatile.Write(ref exitCode, Constants.ExitOk);
                            target.Invoke(target.Close);
                        }
                    }
                    catch (Exception ex)
                    {
                        HandleFailure(target, text, ex, selfTest);
                    }
                });
            });

            using var timeout = new Timer(
                _ => window.Invoke(window.Close),
                null,
                selfTest ? TimeSpan.FromSeconds(WindowConstants.SelfTestTimeoutSeconds) : Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan);

            window.Load(new Uri($"{scheme}{WindowConstants.SchemeSeparator}{WindowConstants.Host}{WindowConstants.PathSeparator}{WindowConstants.RootPath}"));
            window.WaitForClose();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(StartupMessage(ex));
            return Constants.ExitFailed;
        }
        finally
        {
            closing.Cancel();
            closing.Dispose();
        }
        return selfTest ? Volatile.Read(ref exitCode) : Constants.ExitOk;
    }

    // Sets the size and minimum size for the screen's scale, kept within the screen's work area, and centres the window.
    private static void FitToScreen(PhotinoWindow window)
    {
        var scale = OperatingSystem.IsWindows() ? window.ScreenDpi / (double)WindowConstants.StandardDpi : WindowConstants.UnscaledFactor;
        var area = window.MainMonitor.WorkArea;
        window.SetMinSize(Fit(WindowConstants.WindowMinWidth, scale, area.Width), Fit(WindowConstants.WindowMinHeight, scale, area.Height))
            .SetSize(Fit(WindowConstants.WindowWidth, scale, area.Width), Fit(WindowConstants.WindowHeight, scale, area.Height))
            .Center();
    }

    // The size scaled for the screen, no larger than limit when limit is known.
    private static int Fit(int size, double scale, int limit)
    {
        var scaled = (int)Math.Round(size * Math.Max(scale, WindowConstants.UnscaledFactor));
        return limit > 0 ? Math.Min(scaled, limit) : scaled;
    }

    private static void HandleFailure(PhotinoWindow window, string text, Exception ex, bool selfTest)
    {
        Console.Error.WriteLine(WindowConstants.HandlerFailed + ex.Message);
        try
        {
            if (selfTest)
            {
                window.Invoke(window.Close);
                return;
            }
            var reply = ErrorReply(text, ex.Message);
            if (reply is not null)
            {
                window.Invoke(() => window.SendWebMessage(reply));
            }
        }
        catch (Exception inner)
        {
            Console.Error.WriteLine(WindowConstants.HandlerFailed + inner.Message);
        }
    }

    private static string? ErrorReply(string text, string error)
    {
        JsonElement id;
        try
        {
            using var request = JsonDocument.Parse(text);
            if (!request.RootElement.TryGetProperty(WindowConstants.IdProperty, out var found))
            {
                return null;
            }
            id = found.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WritePropertyName(WindowConstants.IdProperty);
            id.WriteTo(writer);
            writer.WriteBoolean(WindowConstants.OkProperty, false);
            writer.WriteString(WindowConstants.ErrorProperty, error);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string StartupMessage(Exception ex)
    {
        if (OperatingSystem.IsWindows() && ex is DllNotFoundException or COMException)
        {
            return WindowConstants.WebView2Missing;
        }
        if (OperatingSystem.IsLinux() && ex is DllNotFoundException)
        {
            return WindowConstants.WebKitMissing;
        }
        return ex.Message;
    }

    private static Stream? OpenResource(Assembly assembly, string url, out string contentType)
    {
        var path = new Uri(url).AbsolutePath.TrimStart(WindowConstants.PathSeparator);
        if (path.Length == 0)
        {
            path = WindowConstants.RootPath;
        }
        contentType = ContentTypeFor(path);
        return assembly.GetManifestResourceStream(
            WindowConstants.ResourcePrefix + path.Replace(WindowConstants.PathSeparator, WindowConstants.ResourceSeparator));
    }

    private static string ContentTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        WindowConstants.ExtensionHtml => WindowConstants.ContentTypeHtml,
        WindowConstants.ExtensionJs => WindowConstants.ContentTypeJs,
        WindowConstants.ExtensionCss => WindowConstants.ContentTypeCss,
        WindowConstants.ExtensionSvg => WindowConstants.ContentTypeSvg,
        WindowConstants.ExtensionPng => WindowConstants.ContentTypePng,
        WindowConstants.ExtensionWoff2 => WindowConstants.ContentTypeWoff2,
        _ => WindowConstants.ContentTypeOther,
    };

    // The request's type, or null when the text isn't a JSON object with a text type.
    private static string? ReadType(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(WindowConstants.MessageTypeProperty, out var type)
                && type.ValueKind == JsonValueKind.String
                    ? type.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
