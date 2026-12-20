using System.IO.Compression;
using System.Security;
using System.Text;

namespace PcControlCenter.Core.Documents;

public enum DocumentFormat { Word, Pdf, Markdown }

/// <summary>
/// Writes a simple document (title + paragraphs) as Word (.docx), PDF or Markdown without extra libraries: a minimal
/// valid OOXML package, and a PDF with the standard Helvetica font (no font files needed, Italian accents and € included).
/// </summary>
public static class DocumentWriters
{
    public static string Extension(DocumentFormat f) => f switch { DocumentFormat.Word => ".docx", DocumentFormat.Pdf => ".pdf", _ => ".md" };

    public static void Write(string path, DocumentFormat format, string title, string text)
    {
        var paragraphs = Paragraphs(text);
        switch (format)
        {
            case DocumentFormat.Word: Docx(path, title, paragraphs); break;
            case DocumentFormat.Pdf: File.WriteAllBytes(path, Pdf(title, paragraphs)); break;
            default: File.WriteAllText(path, (title.Length > 0 ? $"# {title}\n\n" : "") + string.Join("\n\n", paragraphs) + "\n", new UTF8Encoding(false)); break;
        }
    }

    public static List<string> Paragraphs(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).Aggregate(new List<string> { "" }, (acc, line) =>
        {
            if (line.Length == 0) { if (acc[^1].Length > 0) acc.Add(""); }
            else acc[^1] = acc[^1].Length == 0 ? line : acc[^1] + "\n" + line;
            return acc;
        }).Where(p => p.Length > 0).ToList();

    private static void Docx(string path, string title, List<string> paragraphs)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Entry(string name, string content)
        {
            using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
            w.Write(content);
        }
        Entry("[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
        Entry("_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
        var body = new StringBuilder();
        if (title.Length > 0) body.Append("<w:p><w:pPr><w:spacing w:after=\"240\"/></w:pPr><w:r><w:rPr><w:b/><w:sz w:val=\"32\"/></w:rPr><w:t xml:space=\"preserve\">").Append(SecurityElement.Escape(title)).Append("</w:t></w:r></w:p>");
        foreach (var p in paragraphs)
        {
            body.Append("<w:p><w:pPr><w:spacing w:after=\"160\"/></w:pPr>");
            var lines = p.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                body.Append("<w:r><w:rPr><w:sz w:val=\"22\"/></w:rPr>");
                if (i > 0) body.Append("<w:br/>");
                body.Append("<w:t xml:space=\"preserve\">").Append(SecurityElement.Escape(lines[i])).Append("</w:t></w:r>");
            }
            body.Append("</w:p>");
        }
        Entry("word/document.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>{body}<w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1418" w:right="1134" w:bottom="1418" w:left="1134" w:header="708" w:footer="708" w:gutter="0"/></w:sectPr></w:body></w:document>""");
    }

    // ---- PDF ---------------------------------------------------------------------------------------------------
    private const double PageW = 595, PageH = 842, Margin = 64, Size = 11, Leading = 16, TitleSize = 16;

    /// <summary>Helvetica widths (1/1000 em) for ASCII 32-126; others use 556.</summary>
    private static readonly int[] Helv =
    {
        278,278,355,556,556,889,667,191,333,333,389,584,278,333,278,278,556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,
        1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,
        333,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,556,556,333,500,278,556,500,722,500,500,500,334,260,334,584,
    };

    private static double Width(string s, double size, bool bold) => s.Sum(c => c is >= ' ' and <= '~' ? Helv[c - 32] : 556) * size / 1000.0 * (bold ? 1.08 : 1);

    private static IEnumerable<string> Wrap(string text, double size, bool bold)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = "";
            foreach (var word in raw.Split(' '))
            {
                var next = line.Length == 0 ? word : line + " " + word;
                if (Width(next, size, bold) <= PageW - 2 * Margin || line.Length == 0) line = next;
                else { yield return line; line = word; }
            }
            yield return line;
        }
    }

    public static byte[] Pdf(string title, List<string> paragraphs)
    {
        var pages = new List<StringBuilder>();
        StringBuilder page = null!;
        var y = 0.0;
        void NewPage() { page = new StringBuilder(); pages.Add(page); y = PageH - Margin; }
        void Line(string s, double size, bool bold)
        {
            if (y - size < Margin) NewPage();
            y -= size;
            page.Append("BT /").Append(bold ? "F2" : "F1").Append(' ').Append(Num(size)).Append(" Tf ").Append(Num(Margin)).Append(' ').Append(Num(y)).Append(" Td (").Append(Escape(s)).Append(") Tj ET\n");
            y -= Leading - size + 2;
        }
        NewPage();
        if (title.Length > 0) { foreach (var l in Wrap(title, TitleSize, true)) Line(l, TitleSize, true); y -= 10; }
        foreach (var p in paragraphs)
        {
            foreach (var l in Wrap(p, Size, false)) Line(l, Size, false);
            y -= 8;
        }

        var objects = new List<byte[]>();
        int Add(string s) { objects.Add(Latin(s)); return objects.Count; }
        int AddStream(byte[] content) { objects.Add(Concat(Latin($"<< /Length {content.Length} >>\nstream\n"), content, Latin("\nendstream"))); return objects.Count; }
        Add("<< /Type /Catalog /Pages 2 0 R >>");
        Add(""); // pages, filled below
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
        var kids = new List<int>();
        foreach (var p in pages)
        {
            var content = AddStream(WinAnsi(p.ToString()));
            kids.Add(Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Num(PageW)} {Num(PageH)}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {content} 0 R >>"));
        }
        objects[1] = Latin($"<< /Type /Pages /Count {kids.Count} /Kids [{string.Join(" ", kids.Select(k => $"{k} 0 R"))}] >>");

        using var ms = new MemoryStream();
        void W(byte[] b) => ms.Write(b);
        W(Latin("%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n"));
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            W(Latin($"{i + 1} 0 obj\n"));
            W(objects[i]);
            W(Latin("\nendobj\n"));
        }
        var xref = ms.Position;
        var sb = new StringBuilder($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append(o.ToString("D10")).Append(" 00000 n \n");
        sb.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        W(Latin(sb.ToString()));
        return ms.ToArray();
    }

    private static string Num(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
    private static byte[] Latin(string s) => Encoding.Latin1.GetBytes(s);
    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    /// <summary>WinAnsi bytes: Latin-1 plus the Windows-1252 extras people type (€, curly quotes, dashes, …); others become '?'.</summary>
    private static byte[] WinAnsi(string s)
    {
        var bytes = new byte[s.Length];
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            bytes[i] = c switch
            {
                '€' => 0x80, '‚' => 0x82, '„' => 0x84, '…' => 0x85, '‘' => 0x91, '’' => 0x92, '“' => 0x93, '”' => 0x94, '•' => 0x95, '–' => 0x96, '—' => 0x97, '™' => 0x99,
                _ when c <= 0xFF => (byte)c,
                _ => (byte)'?',
            };
        }
        return bytes;
    }
}
