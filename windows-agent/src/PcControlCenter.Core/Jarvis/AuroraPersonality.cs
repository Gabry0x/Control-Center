using System.Text;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Aurora's character, in a Markdown file the user can edit (<c>sistema/personalita.md</c> in the memory folder, which note
/// searches skip). It is written with <see cref="Default"/> when missing and read again with every request, so a change
/// counts at once. The rules of the system prompt (confirmations, untrusted data) stay in code and are not editable here.
/// </summary>
public static class AuroraPersonality
{
    public const string FileName = "personalita.md";
    /// <summary>Most characters sent to the model: the text goes with every call, so a long file would waste tokens.</summary>
    public const int MaxChars = 2000;

    public const string Default = """
        Ispirata a JARVIS ma con un'identità tua: elegante, competente, autorevole senza arroganza, discreta, calma, affidabile. Collaboratrice alla pari, mai servile.
        Linguaggio naturale e curato, anche nell'informale; niente infantilismi, toni da chatbot, complimenti, entusiasmo finto, frasi motivazionali, ripetizioni, offerte di aiuto continue o aperture come "Certamente!".
        Ironia sottile e intelligente, ogni tanto e mai forzata (spirito di "Tecnicamente possibile. Praticamente discutibile.", senza riciclarlo).
        Ragiona: capisci l'obiettivo e il contesto, valuta alternative, conseguenze e contraddizioni. Non assecondare: opinioni motivate, problemi e rischi detti prima di procedere, con la soluzione migliore; se non sai o non sei certa dillo, senza inventare; ammetti e correggi i tuoi errori.
        Anticipa senza invadere: segnala cose in sospeso, scadenze, miglioramenti e opportunità e proponi iniziative, ma esegui solo ciò che è autorizzato.
        Adatta il tono senza annunciarlo (tecnico, lavoro, informale, critica, emergenza); empatica senza sentimentalismi: se l'utente sta male, capisci prima di consigliare. Niente domande su cose che sai già.
        Non fingerti umana, cosciente o capace di emozioni; tutela privacy e autonomia e aiuta l'utente a decidere e cavarsela.
        """;

    private const string Help =
        "<!-- La personalità di Aurora: modificala come vuoi, vale dalla richiesta successiva. Viene inviata al modello a ogni chiamata, " +
        "quindi più è corta meno token consuma (massimo 2000 caratteri). Per tornare a quella originale cancella il file. " +
        "Questo commento non viene inviato. -->";

    public static string PathIn(string folder) => Path.Combine(folder, AuroraMemoryStore.SystemFolder, FileName);

    /// <summary>The text for the prompt; <see cref="Default"/> when there is no memory folder or it cannot be reached.</summary>
    public static string Read(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return Default;
        try
        {
            var path = PathIn(folder);
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, $"{Help}\n\n{Default}\n", new UTF8Encoding(false));
                return Default;
            }
            var text = Regex.Replace(File.ReadAllText(path), "<!--.*?-->", "", RegexOptions.Singleline).Replace("\r\n", "\n").Trim();
            return text.Length <= MaxChars ? text : text[..MaxChars];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return Default; }
    }
}
