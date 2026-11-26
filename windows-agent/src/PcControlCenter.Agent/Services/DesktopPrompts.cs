namespace PcControlCenter.Agent.Services;

/// <summary>
/// Lets API handlers show something on the PC screen (the tray icon subscribes on Windows). Without a desktop
/// (tests, headless) nothing is shown and <see cref="ShowQr"/> returns false.
/// </summary>
public sealed class DesktopPrompts
{
    public event Action<string, string, string>? QrRequested;
    public event Action? QrDismissed;

    /// <summary>Shows a QR code window with <paramref name="title"/> and an explanation.</summary>
    public bool ShowQr(string content, string title, string text)
    {
        var handler = QrRequested;
        if (handler is null) return false;
        handler(content, title, text);
        return true;
    }

    public void DismissQr() => QrDismissed?.Invoke();
}
