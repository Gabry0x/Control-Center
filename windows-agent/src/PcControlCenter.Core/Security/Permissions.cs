namespace PcControlCenter.Core.Security;

/// <summary>Well-known permissions. Plugins may only perform operations covered by permissions the user granted.</summary>
public static class Permissions
{
    public const string AppLaunch = "app.launch";
    public const string AppClose = "app.close";
    public const string ProcessRead = "process.read";
    public const string WebOpen = "web.open";
    public const string FilesOpen = "files.open";
    public const string AudioControl = "audio.control";
    public const string AudioRead = "audio.read";
    public const string MediaControl = "media.control";
    public const string HardwareRead = "hardware.read";
    public const string SystemPower = "system.power";
    public const string MacroRun = "macro.run";
    public const string PluginInvoke = "plugin.invoke";
    public const string WindowControl = "window.control";
    public const string WebSearch = "web.search";
    public const string MessageSend = "message.send";
    public const string SmartHomeRead = "smarthome.read";
    public const string SmartHomeControl = "smarthome.control";
    public const string GoogleMailRead = "google.mail.read";
    public const string GoogleMailWrite = "google.mail.write";
    public const string GoogleCalendarRead = "google.calendar.read";
    public const string GoogleCalendarWrite = "google.calendar.write";
    public const string WorkspaceManage = "workspace.manage";
    public const string FilesIndex = "files.index";
    public const string FilesRead = "files.read";
    public const string FilesWrite = "files.write";
    public const string KnowledgeRead = "knowledge.read";
    public const string KnowledgeWrite = "knowledge.write";
    public const string DocumentsCreate = "documents.create";
    public const string AiCloudDocuments = "ai.cloud_documents";
    public const string ProjectsRead = "projects.read";
    public const string ProjectsWrite = "projects.write";
    public const string Reminders = "reminders.manage";
    public const string Fridge = "fridge.manage";
    public const string ScreenRead = "screen.read";
    public const string BrowserUse = "browser.use";
    public const string CircuitsDesign = "circuits.design";
    public const string Lessons = "lessons.study";
    public const string KaggleRun = "kaggle.run";

    public static readonly IReadOnlyDictionary<string, string> Descriptions = new Dictionary<string, string>
    {
        [AppLaunch] = "Start applications from the application catalog",
        [AppClose] = "Close running applications",
        [ProcessRead] = "Read the list of running processes",
        [WebOpen] = "Open web pages in the default browser",
        [FilesOpen] = "Open folders and documents",
        [AudioControl] = "Change system volume and audio profiles",
        [AudioRead] = "Read audio state",
        [MediaControl] = "Send media commands (play/pause/next) to players such as Spotify",
        [HardwareRead] = "Read CPU/GPU/RAM usage and temperatures",
        [SystemPower] = "Shut down, restart, sleep or lock the PC",
        [MacroRun] = "Run sequences of other actions",
        [PluginInvoke] = "Invoke actions provided by other modules",
        [WindowControl] = "List, focus, minimize, maximize and close application windows",
        [WebSearch] = "Search the web (the query is sent to the search engine) and read the result titles and links",
        [MessageSend] = "Prepare and send messages (WhatsApp) — every send needs your explicit confirmation",
        [SmartHomeRead] = "Read the state of smart lights, plugs and remotes on the local network",
        [SmartHomeControl] = "Switch smart lights and plugs, change colour and brightness, send IR/RF remote buttons",
        [GoogleMailRead] = "Search and read your Gmail emails and attachments (linked Google account)",
        [GoogleMailWrite] = "Write drafts, reply, forward, archive, label and delete emails — sending and deleting need your confirmation",
        [GoogleCalendarRead] = "Read your Google Calendar events and free time",
        [GoogleCalendarWrite] = "Create, move and change events — deleting, invitations and changes others see need your confirmation",
        [WorkspaceManage] = "Save, change and activate work environments (apps, windows, monitors, folders, audio)",
        [FilesIndex] = "Index the folders you authorise for search (never the whole disk)",
        [FilesRead] = "Read the text of files in the folders you authorise",
        [FilesWrite] = "Rename, move, copy files and send them to the Recycle Bin in the folders you authorise — always with confirmation",
        [KnowledgeRead] = "Read Aurora's knowledge base (your notes, decisions and projects in the memory folder)",
        [KnowledgeWrite] = "Add and change knowledge base pages — Aurora always shows a summary first",
        [DocumentsCreate] = "Create new documents (Word, Excel, PowerPoint, PDF, CSV, Markdown) in the output folder",
        [AiCloudDocuments] = "Send the text of a document to an online AI service — asked every time, with the service named",
        [ProjectsRead] = "Read your projects and tasks",
        [ProjectsWrite] = "Create and change projects and tasks — changes proposed by Aurora need your approval",
        [Reminders] = "Set, list and cancel reminders and timers that arrive as notifications on your phone",
        [BrowserUse] = "Use a browser window of its own to read sites and fill in forms — every send needs your yes; passwords and payments are yours",
        [ScreenRead] = "Take a picture of the screen when you ask about it — read on the PC; sent online only with your yes each time",
        [CircuitsDesign] = "Design circuits with the model on the PC and run the Velxio simulator in Docker (saved in Documents\\Aurora\\Circuiti)",
        [Lessons] = "Prepare lessons with Qwen on the PC, keep them with their quiz and remind you what to review",
        [KaggleRun] = "Send non private jobs to your Kaggle account (the text goes to Kaggle) — asked every time",
        [Fridge] = "Keep the list of the food in your fridge and its expiry dates (in Aurora's memory folder)",
    };
}
