using System.IO.Compression;
using System.Text;
using System.Xml;

namespace PcControlCenter.Core.FileSearch;

/// <summary>
/// Reads the text inside a document, on this PC, for the search index. Nothing leaves the PC. Limits keep memory and
/// time low: big files are skipped and only the first part of the text is kept.
/// </summary>
public static class TextExtractor
{
    public const int MaxChars = 200_000;
    public const long MaxFileBytes = 30L * 1024 * 1024;
    public const int MaxPdfPages = 150;

    private static readonly HashSet<string> Plain = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".tsv", ".log", ".json", ".xml", ".yaml", ".yml", ".ini", ".cfg", ".toml", ".html", ".htm",
        ".cs", ".kt", ".kts", ".java", ".py", ".js", ".ts", ".tsx", ".jsx", ".c", ".h", ".cpp", ".hpp", ".rs", ".go", ".sql", ".sh",
        ".ps1", ".bat", ".gradle", ".css", ".scss", ".tex", ".srt", ".rtf", ".ino",
    };

    private static readonly HashSet<string> Office = new(StringComparer.OrdinalIgnoreCase) { ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp" };

    public static bool CanRead(string extension) => Plain.Contains(extension) || Office.Contains(extension) || extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>The document's text (trimmed to <see cref="MaxChars"/>), or null when the type is not read or it cannot be read.</summary>
    public static string? Extract(string path)
    {
        var ext = Path.GetExtension(path);
        if (!CanRead(ext)) return null;
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes) return null;
            string? text = ext.ToLowerInvariant() switch
            {
                ".pdf" => Pdf(path),
                ".docx" => Zip(path, n => n == "word/document.xml" || n.StartsWith("word/header", StringComparison.Ordinal) || n.StartsWith("word/footer", StringComparison.Ordinal), "p"),
                ".xlsx" => Zip(path, n => n == "xl/sharedStrings.xml" || n.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal), "si"),
                ".pptx" => Zip(path, n => n.StartsWith("ppt/slides/slide", StringComparison.Ordinal), "p"),
                ".odt" or ".ods" or ".odp" => Zip(path, n => n == "content.xml", "p"),
                _ => PlainText(path),
            };
            return text is null ? null : Clean(text);
        }
        catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException)
        {
            // Damaged, encrypted or locked: the file stays findable by name.
            return null;
        }
    }

    private static string PlainText(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[MaxChars];
        var n = reader.ReadBlock(buffer, 0, buffer.Length);
        var s = new string(buffer, 0, n);
        return Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm" or ".xml" or ".rtf" ? System.Text.RegularExpressions.Regex.Replace(s, @"<[^>]{0,400}>|\\[a-z]+-?\d* ?|[{}]", " ") : s;
    }

    /// <summary>Text nodes of the XML parts of an Office/OpenDocument zip; a new line after each <paramref name="block"/> element.</summary>
    private static string Zip(string path, Func<string, bool> parts, string block)
    {
        using var zip = ZipFile.OpenRead(path);
        var sb = new StringBuilder();
        foreach (var entry in zip.Entries.Where(e => parts(e.FullName)).OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            if (entry.Length > 50L * 1024 * 1024) continue;
            using var stream = entry.Open();
            using var xml = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true });
            while (xml.Read() && sb.Length < MaxChars)
            {
                if (xml.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace) sb.Append(xml.Value);
                else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == block) sb.Append('\n');
                else if (xml.NodeType == XmlNodeType.Element && xml.LocalName is "tab" or "s") sb.Append(' ');
            }
            sb.Append('\n');
            if (sb.Length >= MaxChars) break;
        }
        return sb.ToString();
    }

    private static string Pdf(string path)
    {
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(path);
        var sb = new StringBuilder();
        foreach (var page in pdf.GetPages().Take(MaxPdfPages))
        {
            sb.Append(page.Text).Append('\n');
            if (sb.Length >= MaxChars) break;
        }
        return sb.ToString();
    }

    private static string Clean(string s)
    {
        if (s.Length > MaxChars) s = s[..MaxChars];
        s = System.Text.RegularExpressions.Regex.Replace(s, @"[ \t\u00A0]+", " ");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\n\s*\n+", "\n");
        return s.Trim();
    }
}
