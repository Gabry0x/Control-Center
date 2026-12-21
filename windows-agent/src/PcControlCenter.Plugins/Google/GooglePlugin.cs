namespace PcControlCenter.Plugins.Google;

/// <summary>
/// Gmail and Google Calendar as abilities of Aurora (no screens of their own): the tools below are what the AI calls.
/// Modules: <see cref="GoogleAccount"/> (authentication), <see cref="GoogleApi"/> (API manager: tokens, retries, errors),
/// <see cref="GmailTools"/>, <see cref="CalendarTools"/>, <see cref="GoogleContext"/> (context of recent operations).
/// Without a linked account every tool answers that Google must be connected in the app's settings.
/// </summary>
public sealed class GooglePlugin : BuiltinPlugin
{
    public const string GmailCategory = "gmail";
    public const string CalendarCategory = "calendar";

    private readonly GmailTools _gmail;
    private readonly CalendarTools _calendar;
    private readonly GmailWriteTools _gmailWrite;
    private readonly CalendarWriteTools _calendarWrite;
    private readonly GoogleFlows _flows;

    /// <param name="pending">Where sensitive operations wait for the user's "sì" (shared with Aurora).</param>
    public GooglePlugin(GoogleAccount account, GoogleContext context, IShellOpener shell, TimeProvider? time = null, Func<string>? downloads = null,
        PcControlCenter.Core.Jarvis.PendingActions? pending = null)
    {
        var t = time ?? TimeProvider.System;
        var api = new GoogleApi(account);
        Context = context;
        Pending = pending ?? new PcControlCenter.Core.Jarvis.PendingActions(t);
        _gmail = new GmailTools(api, context, t, shell, downloads ?? DefaultDownloads);
        _calendar = new CalendarTools(api, context, t);
        _gmailWrite = new GmailWriteTools(api, context, _gmail, Pending);
        _calendarWrite = new CalendarWriteTools(api, context, _calendar, t, Pending);
        _flows = new GoogleFlows(api, context, _gmail, _calendar, t, Pending);
    }

    public PcControlCenter.Core.Jarvis.PendingActions Pending { get; }

    public GoogleContext Context { get; }

    /// <summary>Attachments are saved in Downloads\Aurora.</summary>
    public static string DefaultDownloads() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Aurora");

    protected override string Id => "com.pcc.google";
    protected override string Name => "Google (Gmail e Calendar)";
    protected override string Description => "Gmail and Google Calendar for Aurora, through the user's linked Google account.";
    protected override string Icon => "mail";
    protected override string[] RequestedPermissions => new[] { P.GoogleMailRead, P.GoogleMailWrite, P.GoogleCalendarRead, P.GoogleCalendarWrite, P.FilesOpen };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    /// <summary>Emails summarised by the model on the PC; null = not available.</summary>
    public Func<GoogleApi, GmailTools, GmailPrivate>? OnPc { get; init; }

    protected override IEnumerable<IActionHandler> Build() =>
        (OnPc is null ? Enumerable.Empty<IActionHandler>() : new[] { OnPc(_gmail.Api, _gmail).Handler() })
        .Concat(_gmail.Handlers()).Concat(_gmailWrite.Handlers()).Concat(_calendar.Handlers()).Concat(_calendarWrite.Handlers()).Concat(_flows.Handlers());
}
