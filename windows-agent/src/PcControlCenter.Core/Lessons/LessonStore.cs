using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Lessons;

/// <summary>One slide: a few points, what Aurora says, and optionally a formula, a chain of blocks and the classmate's line.</summary>
public sealed class LessonCard
{
    public string Title { get; set; } = "";
    public List<string> Points { get; set; } = new();
    public string? Formula { get; set; }
    /// <summary>A simple drawing: blocks linked left to right.</summary>
    public List<string> Flow { get; set; } = new();
    public LessonChart? Chart { get; set; }
    /// <summary>A circuit schematic as SVG, drawn on the PC.</summary>
    public string? Schematic { get; set; }
    /// <summary>The web pages the slide was written from.</summary>
    public List<LessonSource> Sources { get; set; } = new();
    /// <summary>The explanation sentence by sentence, with what to point at; empty = only <see cref="Speech"/>.</summary>
    public List<LessonStep> Steps { get; set; } = new();
    public string Speech { get; set; } = "";
    /// <summary>A question or objection of the classmate, said in a second voice.</summary>
    public string? Mate { get; set; }
    /// <summary>Aurora's short reply to the classmate.</summary>
    public string? Reply { get; set; }
}

public sealed class LessonQuestion
{
    public string Question { get; set; } = "";
    public List<string> Options { get; set; } = new();
    public int Answer { get; set; }
    public string Why { get; set; } = "";
    /// <summary>0 = nothing to review; 1, 2, 3 = which of the three reviews comes next.</summary>
    public int Stage { get; set; }
    /// <summary>yyyy-MM-dd of the next review.</summary>
    public string? Due { get; set; }
}

/// <summary>A doubt asked during the lesson and the slide that answered it.</summary>
public sealed class LessonDoubt
{
    public string Question { get; set; } = "";
    public LessonCard Slide { get; set; } = new();
}

public sealed class Lesson
{
    public const string Preparing = "preparing", Ready = "ready", Failed = "failed";

    public string Id { get; set; } = "";
    public string Topic { get; set; } = "";
    public string Title { get; set; } = "";
    public string State { get; set; } = Preparing;
    public string? Error { get; set; }
    public string Model { get; set; } = "";
    /// <summary>Made from a document: kept only on this PC and never sent to an online model or searched on the web. Aurora's neural voice still reads it (the user chose so).</summary>
    public bool Private { get; set; }
    /// <summary>A lesson on a circuit the user gave a picture of: the circuit read from it (JSON), the picture kept on this PC.</summary>
    public string? Circuit { get; set; }
    public bool HasPicture { get; set; }
    /// <summary>What the user should check: the schematic was redrawn from a picture.</summary>
    public string? Warning { get; set; }
    public DateTime Created { get; set; }
    public List<LessonCard> Cards { get; set; } = new();
    public List<LessonQuestion> Quiz { get; set; } = new();
    /// <summary>Slides made to answer the user's doubts, oldest first.</summary>
    public List<LessonDoubt> Asked { get; set; } = new();
    public int? Score { get; set; }
    /// <summary>While preparing on the PC: steps finished and in total (0 = not known).</summary>
    public int Done { get; set; }
    public int Total { get; set; }
}

/// <summary>A question whose review day has come.</summary>
public sealed record LessonReview(string LessonId, string LessonTitle, int Index, LessonQuestion Question);

/// <summary>
/// One file per lesson, with no limit on how many: a lesson goes only when the user deletes it. Lessons about a topic
/// live in Aurora's memory folder (<c>lezioni/&lt;id&gt;.json</c>, so every device sees them); the private ones (from a
/// document or a personal picture) stay in the PC's data folder, because the memory folder may be synced to Google Drive.
/// </summary>
public sealed partial class LessonStore
{
    public const string Folder = "lezioni";
    /// <summary>Days after a wrong answer, then after each right one.</summary>
    public static readonly int[] ReviewDays = { 1, 3, 7 };

    private readonly Func<string> _memoryFolder;
    private readonly string _localFolder;
    private readonly TimeProvider _time;
    private readonly object _lock = new();

    public LessonStore(Func<string> memoryFolder, string localFolder, TimeProvider? time = null)
    {
        _memoryFolder = memoryFolder;
        _localFolder = localFolder;
        _time = time ?? TimeProvider.System;
    }

    public DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
    private string Where(bool local) => local ? _localFolder : Path.Combine(_memoryFolder(), Folder);

    /// <summary>Only these become file names: an id from a request cannot reach anything else.</summary>
    [GeneratedRegex("^[A-Za-z0-9-]{1,40}$")]
    private static partial Regex ValidId();

    private static Lesson? Load(string file)
    {
        try
        {
            var lesson = JsonSerializer.Deserialize<Lesson>(System.IO.File.ReadAllText(file), Actions.JsonOptions.Default);
            return lesson is not null && ValidId().IsMatch(lesson.Id) ? lesson : null;
        }
        // Half-synced or damaged: left where it is, skipped.
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public IReadOnlyList<Lesson> All()
    {
        lock (_lock)
            return new[] { false, true }.Select(Where).Where(Directory.Exists)
                .SelectMany(d => Directory.EnumerateFiles(d, "*.json")).Select(Load).OfType<Lesson>()
                .OrderByDescending(l => l.Created).ToList();
    }

    public Lesson? Get(string id)
    {
        if (!ValidId().IsMatch(id)) return null;
        lock (_lock)
        {
            foreach (var local in new[] { false, true })
            {
                var file = Path.Combine(Where(local), id + ".json");
                if (System.IO.File.Exists(file)) return Load(file);
            }
            return null;
        }
    }

    public void Put(Lesson lesson)
    {
        if (!ValidId().IsMatch(lesson.Id)) throw new ArgumentException("Lezione non valida");
        lock (_lock)
        {
            var folder = Where(lesson.Private);
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, lesson.Id + ".json");
            System.IO.File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(lesson, Actions.JsonOptions.Default));
            System.IO.File.Move(file + ".tmp", file, overwrite: true);
            // It changed place (a picture turned out not to be personal): one copy only.
            var other = Path.Combine(Where(!lesson.Private), lesson.Id + ".json");
            if (System.IO.File.Exists(other)) System.IO.File.Delete(other);
        }
    }

    public const int MaxAsked = 30;

    public void AddAsked(string id, string question, LessonCard slide)
    {
        lock (_lock)
        {
            if (Get(id) is not { } lesson) return;
            lesson.Asked.Add(new LessonDoubt { Question = question, Slide = slide });
            if (lesson.Asked.Count > MaxAsked) lesson.Asked.RemoveRange(0, lesson.Asked.Count - MaxAsked);
            Put(lesson);
        }
    }

    private string PictureFile(string id) => Path.Combine(_localFolder, "pictures", id + ".jpg");

    /// <summary>The picture a lesson was made from: only on this PC, never in the memory folder.</summary>
    public void SavePicture(string id, byte[] jpeg)
    {
        if (!ValidId().IsMatch(id)) throw new ArgumentException("Lezione non valida");
        Directory.CreateDirectory(Path.GetDirectoryName(PictureFile(id))!);
        System.IO.File.WriteAllBytes(PictureFile(id), jpeg);
    }

    public byte[]? Picture(string id) =>
        Get(id) is { HasPicture: true } && System.IO.File.Exists(PictureFile(id)) ? System.IO.File.ReadAllBytes(PictureFile(id)) : null;

    public bool Delete(string id)
    {
        lock (_lock)
        {
            if (Get(id) is not { } lesson) return false;
            foreach (var file in new[] { Path.Combine(Where(false), id + ".json"), Path.Combine(Where(true), id + ".json"), lesson.HasPicture ? PictureFile(id) : null })
                if (file is not null && System.IO.File.Exists(file)) System.IO.File.Delete(file);
            return true;
        }
    }

    public IReadOnlyList<LessonReview> Due()
    {
        var today = Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return All().SelectMany(l => l.Quiz.Select((q, i) => new LessonReview(l.Id, l.Title, i, q)))
            .Where(r => r.Question.Stage > 0 && string.CompareOrdinal(r.Question.Due, today) <= 0).ToList();
    }

    /// <summary>
    /// Records answers (question index → chosen option). A wrong one is scheduled for tomorrow; a right one on a question
    /// under review moves to the next, longer gap, and after the third it is learnt. Returns how many were right.
    /// </summary>
    public int Answer(string id, IReadOnlyList<(int Question, int Choice)> answers)
    {
        lock (_lock)
        {
            var lesson = Get(id) ?? throw new InvalidOperationException("Quella lezione non c'è più");
            var right = 0;
            foreach (var (index, choice) in answers.DistinctBy(a => a.Question))
            {
                if (index < 0 || index >= lesson.Quiz.Count) throw new ArgumentException("Domanda inesistente");
                var q = lesson.Quiz[index];
                if (choice == q.Answer)
                {
                    right++;
                    // Answering again before the day does not count as a review.
                    if (q.Stage > 0 && string.CompareOrdinal(q.Due, Day(0)) <= 0) Schedule(q, q.Stage + 1);
                }
                else Schedule(q, 1);
            }
            if (answers.Count >= lesson.Quiz.Count) lesson.Score = right;
            Put(lesson);
            return right;
        }
    }

    private string Day(int after) => Today.AddDays(after).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void Schedule(LessonQuestion q, int stage)
    {
        if (stage > ReviewDays.Length) { q.Stage = 0; q.Due = null; return; }
        q.Stage = stage;
        q.Due = Day(ReviewDays[stage - 1]);
    }
}
