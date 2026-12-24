using PcControlCenter.Core.Documents;
using PcControlCenter.Core.Lessons;

namespace PcControlCenter.Plugins.Lessons;

/// <summary>"Lezioni": Aurora teaches a subject or a document, with slides, voice and quiz, written by Qwen on the PC.</summary>
public sealed class LessonsPlugin(LessonService service, DocumentService documents) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.lessons";
    public LessonService Service => service;
    public DocumentService Documents => documents;

    protected override string Id => PluginId;
    protected override string Name => "Lezioni";
    protected override string Description => "Lessons with slides, voice and quiz on any subject or on your documents, written by Qwen on the PC.";
    protected override string Icon => "school";
    protected override string[] RequestedPermissions => new[] { P.Lessons, P.FilesRead };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "lessons.create", Title = "Prepare a lesson", Category = "lessons",
            Description = "Prepares a university-level lesson (slides, voice, quiz) on a subject, written by the model on the PC; the user opens it in Aurora OS → Lezioni. " +
                          "Only when the user asks for a lesson or to be taught or quizzed on a subject: do not write it yourself. " +
                          "For a document, or to explain a circuit in a photo or screenshot, pass its id from search_files.",
            RequiredPermissions = new[] { P.Lessons }, AiToolName = "create_lesson",
            Parameters = new[]
            {
                Builtin.Str("topic", "The subject, in the user's words", maxLength: 500),
                new ParameterSpec { Name = "cards", Kind = ParameterKind.Integer, Min = LessonService.MinCards, Max = LessonService.MaxCards, Required = false, Description = "Number of slides, default 10" },
                new ParameterSpec { Name = "classmate", Kind = ParameterKind.Boolean, Required = false, Description = "false to leave out the classmate's questions" },
                new ParameterSpec { Name = "id", Kind = ParameterKind.Integer, Required = false, Min = 1, Description = "id of a file returned by search_files" },
            },
        }, (ctx, _) =>
        {
            try
            {
                DocumentText? doc = null;
                byte[]? picture = null;
                if (ctx.GetInt("id") is { } file && (picture = documents.ReadPicture(file)?.Picture) is null)
                {
                    doc = documents.Read(file);
                    if (doc is null) return Task.FromResult(ActionResult.Fail("Non riesco a leggere quel file: rifai la ricerca"));
                }
                var lesson = service.Start(new LessonRequest(ctx.RequireString("topic"), ctx.GetInt("cards") ?? LessonService.DefaultCards,
                    !ctx.Action.Parameters.ContainsKey("classmate") || ctx.GetBool("classmate"), doc) { CircuitPicture = picture });
                return Task.FromResult(ActionResult.Ok($"Preparo la lezione con {lesson.Model} sul PC. È di livello universitario e ci vuole un bel po': la trovi in Aurora OS → Lezioni.",
                    new JsonObject { ["id"] = lesson.Id }));
            }
            catch (ArgumentException e) { return Task.FromResult(ActionResult.Fail(e.Message)); }
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "lessons.list", Title = "Lessons and review", Category = "lessons", ReadOnly = true,
            Description = "The user's lessons and how many quiz questions are due for review today.",
            RequiredPermissions = new[] { P.Lessons }, AiToolName = "list_lessons",
        }, (_, _) =>
        {
            // Lessons made from documents are not named: their titles may say what the document is about.
            var all = service.All().Where(l => !l.Private).Take(10).ToList();
            var due = service.Store.Due().Count;
            var text = all.Count == 0 ? "Non hai ancora lezioni." : "Le tue lezioni: " + string.Join("; ", all.Select(l => $"«{l.Title}»" + (l.State == Lesson.Preparing ? " (in preparazione)" : l.State == Lesson.Failed ? " (non riuscita)" : "")));
            return Task.FromResult(ActionResult.Ok(text + (due > 0 ? $". Da ripassare oggi: {due} domande." : "")));
        });
    }
}
