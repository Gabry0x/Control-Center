namespace PcControlCenter.Core.Browser;

/// <summary>One thing on a page that can be used, with the number the model refers to it by.</summary>
/// <param name="Kind">link, button, field, select or check.</param>
/// <param name="Submit">Pressing it sends its form.</param>
/// <param name="SearchForm">Its form only searches the site (a GET with one search box): sending it changes nothing.</param>
public sealed record PageElement(int Id, string Kind, string Name, string Value = "", string InputType = "", string Href = "",
    bool Submit = false, bool SearchForm = false, string Autocomplete = "", IReadOnlyList<string>? Options = null);

/// <summary>What is on the page now: readable text and the usable elements. Everything in it is untrusted.</summary>
public sealed record PageSnapshot(string Url, string Title, string Text, IReadOnlyList<PageElement> Elements);

/// <summary>A browser window the agent drives. It refuses local addresses, downloads, popups and unapproved form posts.</summary>
public interface IBrowserSession : IAsyncDisposable
{
    Task OpenAsync(Uri url, CancellationToken ct);
    Task<PageSnapshot> SnapshotAsync(CancellationToken ct);
    Task ClickAsync(int id, CancellationToken ct);
    Task TypeAsync(int id, string text, CancellationToken ct);
    Task ChooseAsync(int id, string option, CancellationToken ct);
    Task EnterAsync(int id, CancellationToken ct);
    Task BackAsync(CancellationToken ct);
    /// <summary>A JPEG of the window with element <paramref name="highlight"/> outlined; null when it cannot be taken.</summary>
    Task<byte[]?> ScreenshotAsync(int highlight, CancellationToken ct);
    /// <summary>Lets the page send a form for a while (default a few seconds): a send the user approved, a site search, a check the user does.</summary>
    void AllowFormPost(TimeSpan? window = null);
    /// <summary>Leave the window open when disposed: the user has something to finish in it.</summary>
    bool KeepOpen { get; set; }
    /// <summary>False once the window is closed or the browser is gone.</summary>
    bool Alive { get; }
}

public interface IBrowserLauncher
{
    /// <summary>A browser Aurora can drive is installed.</summary>
    bool IsAvailable { get; }
    Task<IBrowserSession> LaunchAsync(CancellationToken ct);
    /// <summary>An ordinary window on Aurora's profile for the user to sign in: nothing drives it.</summary>
    Task SignInAsync(Uri? site, CancellationToken ct);
}

public sealed record BrowserField(string Label, string Value);

/// <summary>What the user is asked before something leaves the browser. <paramref name="Screenshot"/> is a JPEG.</summary>
public sealed record BrowserQuestion(string Title, string Message, string Site, IReadOnlyList<BrowserField> Fields, byte[]? Screenshot)
{
    /// <summary>What the two buttons say.</summary>
    public string Yes { get; init; } = "Invia";
    public string No { get; init; } = "Ferma";
    /// <summary>The question is "have you done it?": "fatto" answers yes.</summary>
    public bool Done { get; init; }
}

/// <summary>Where a task is, for the phone's screen. <paramref name="Now"/> is null once it ended; <paramref name="Open"/>: the window stays on the PC.</summary>
public sealed record BrowserProgress(string Site, IReadOnlyList<string> Steps, string? Now, int Step, bool Running, bool Done, bool Open, string? Answer, byte[]? Screenshot);
