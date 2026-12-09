namespace DiffBeacon.App;

/// <summary>
/// WinMerge の gettext カタログ（.po）を読む。アプリの表示言語の正本は、同梱の Translations ディレクトリ。
/// UI の固定日本語は Japanese.po の訳と揃えてあり、ここは他言語の msgstr を msgid から引く。
/// </summary>
internal sealed class PoCatalog
{
    private readonly Dictionary<string, string> _messages;

    private PoCatalog(string language, Dictionary<string, string> messages)
    {
        Language = language;
        _messages = messages;
    }

    /// <summary>ファイル名から取った言語名（Japanese など）。</summary>
    internal string Language { get; }
    /// <summary>訳の件数。</summary>
    internal int Count => _messages.Count;
    /// <summary>msgid と訳。言語の逆引きに使う。</summary>
    internal IEnumerable<(string Id, string Text)> Messages => _messages.Select(pair => (pair.Key, pair.Value));

    /// <summary>msgid の訳。無ければ msgid を返す。</summary>
    internal string Get(string id) => _messages.TryGetValue(id, out var text) && text.Length > 0 ? text : id;

    /// <summary>一つの .po を読む。複数形は msgstr[0] だけを採用する。</summary>
    internal static PoCatalog Load(string path)
    {
        var language = Path.GetFileNameWithoutExtension(path);
        var messages = new Dictionary<string, string>(StringComparer.Ordinal);
        string? id = null;
        var text = new System.Text.StringBuilder();
        var inText = false;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("msgid ", StringComparison.Ordinal))
            {
                Commit(messages, id, text, inText);
                id = ReadQuoted(line["msgid ".Length..]);
                text.Clear();
                inText = false;
            }
            else if (line.StartsWith("msgstr", StringComparison.Ordinal))
            {
                var quote = line.IndexOf('"');
                if (quote >= 0)
                {
                    text.Append(ReadQuoted(line[quote..]));
                    inText = true;
                }
            }
            else if (inText && line.StartsWith('"'))
                text.Append(ReadQuoted(line));
            else if (line.Length == 0 || line.StartsWith('#'))
            {
                Commit(messages, id, text, inText);
                id = null;
                text.Clear();
                inText = false;
            }
        }
        Commit(messages, id, text, inText);
        return new(language, messages);
    }

    /// <summary>ディレクトリ内の *.po を言語名で読む。ファイルが無ければ空。</summary>
    internal static IReadOnlyDictionary<string, PoCatalog> LoadDirectory(string directory)
    {
        var catalogs = new Dictionary<string, PoCatalog>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(directory)) return catalogs;
        foreach (var path in Directory.EnumerateFiles(directory, "*.po"))
        {
            try
            {
                var catalog = Load(path);
                catalogs[catalog.Language] = catalog;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
            {
                // 一つの壊れたカタログで起動全体を止めない。
            }
        }
        return catalogs;
    }

    /// <summary>実行ファイルの横の Translations、macOS の .app の Contents/Resources/Translations、または開発時のリポジトリにある Translations/WinMerge。</summary>
    internal static string? FindDirectory() => FindDirectory(AppContext.BaseDirectory);

    internal static string? FindDirectory(string startDirectory)
    {
        var current = new DirectoryInfo(startDirectory);
        while (current is not null)
        {
            // .app の署名・公証のため、データは Contents/MacOS ではなく Contents/Resources に置く。
            if (current.Name == "MacOS" && current.Parent is { Name: "Contents" } contents)
            {
                var resources = Path.Combine(contents.FullName, "Resources", "Translations");
                if (ContainsCatalogs(resources)) return resources;
            }
            var flat = Path.Combine(current.FullName, "Translations");
            if (ContainsCatalogs(flat)) return flat;
            var nested = Path.Combine(flat, "WinMerge");
            if (ContainsCatalogs(nested)) return nested;
            current = current.Parent;
        }
        return null;
    }

    /// <summary>ディレクトリ直下に .po があるときだけカタログ置き場にする。</summary>
    private static bool ContainsCatalogs(string directory)
        => Directory.Exists(directory) && Directory.EnumerateFiles(directory, "*.po").Any();

    private static void Commit(Dictionary<string, string> messages, string? id, System.Text.StringBuilder text, bool inText)
    {
        if (inText && !string.IsNullOrEmpty(id)) messages[id] = text.ToString();
    }

    /// <summary>gettext の引用符を外す。\\n、\\t、\\r、\\\\、\\" だけを戻す。</summary>
    private static string ReadQuoted(string text)
    {
        var start = text.IndexOf('"');
        var end = text.LastIndexOf('"');
        if (start < 0 || end <= start) return "";
        var body = text[(start + 1)..end];
        var result = new System.Text.StringBuilder(body.Length);
        for (var index = 0; index < body.Length; index++)
        {
            if (body[index] != '\\' || index + 1 >= body.Length) { result.Append(body[index]); continue; }
            result.Append(body[++index] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', '\\' => '\\', '"' => '"', var other => other });
        }
        return result.ToString();
    }
}
