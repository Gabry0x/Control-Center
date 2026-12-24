using System.Globalization;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Storage;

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
/// Lessons about a topic live in Aurora's memory folder (<c>lezioni/lezioni.json</c>, so every device sees them); the ones
/// made from a document stay in the PC's data folder, because the memory folder may be synced to Google Drive.
/// </summary>
public sealed class LessonStore
{
    public const string Folder = "lezioni";
    public const string FileName = "lezioni.json";
    public const int MaxLessons = 100;
    /// <summary>Days after a wrong answer, then after each right one.</summary>
    public static readonly int[] ReviewDays = { 1, 3, 7 };

    private sealed class Doc { public List<Lesson> Lessons { get; set; } = new(); }

    private readonly Func<string> _memoryFolder;
    private readonly string _localFile;
    private readonly TimeProvider _time;
    private readonly object _lock = new();

    public LessonStore(Func<string> memoryFolder, string localFile, TimeProvider? time = null)
    {
        _memoryFolder = memoryFolder;
        _localFile = localFile;
        _time = time ?? TimeProvider.System;
    }

    public DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
    private string SharedFile => Path.Combine(_memoryFolder(), Folder, FileName);

    private VersionedJsonFile File(bool local) => new(local ? _localFile : SharedFile, currentVersion: 1, time: _time);
    private List<Lesson> Read(bool local) => File(local).Load<Doc>()?.Lessons ?? new();
    private void Write(bool local, List<Lesson> lessons) => File(local).Save(new Doc { Lessons = lessons });

    public IReadOnlyList<Lesson> All()
    {
        lock (_lock) return Read(false).Concat(Read(true)).OrderByDescending(l => l.Created).ToList();
    }

    public Lesson? Get(string id) => All().FirstOrDefault(l => l.Id == id);

    public void Put(Lesson lesson)
    {
        lock (_lock)
        {
            var list = Read(lesson.Private);
            var i = list.FindIndex(l => l.Id == lesson.Id);
            if (i < 0) list.Insert(0, lesson); else list[i] = lesson;
            Write(lesson.Private, list.OrderByDescending(l => l.Created).Take(MaxLessons).ToList());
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

    private string PictureFile(string id) => Path.Combine(Path.GetDirectoryName(_localFile)!, "pictures", id + ".jpg");

    /// <summary>The picture a circuit lesson was made from: only on this PC, never in the memory folder.</summary>
    public void SavePicture(string id, byte[] jpeg)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PictureFile(id))!);
        System.IO.File.WriteAllBytes(PictureFile(id), jpeg);
    }

    public byte[]? Picture(string id) =>
        Get(id) is { HasPicture: true } && System.IO.File.Exists(PictureFile(id)) ? System.IO.File.ReadAllBytes(PictureFile(id)) : null;

    public bool Delete(string id)
    {
        lock (_lock)
        {
            // Only ids of lessons become file names.
            if (Get(id) is { HasPicture: true })
                try { System.IO.File.Delete(PictureFile(id)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            foreach (var local in new[] { false, true })
            {
                var list = Read(local);
                if (list.RemoveAll(l => l.Id == id) == 0) continue;
                Write(local, list);
                return true;
            }
            return false;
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
