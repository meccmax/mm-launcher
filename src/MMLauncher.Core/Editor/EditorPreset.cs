using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MMLauncher.Core.Config;

namespace MMLauncher.Core.Editor;

/// <summary>One mod in a preset, in load order.</summary>
public sealed class PresetMod
{
    public ulong Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>A named list of mods to load with the DayZ Editor.</summary>
public sealed class EditorPreset : System.ComponentModel.INotifyPropertyChanged
{
    private string _name = "";
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            PropertyChanged?.Invoke(this, new(nameof(Name)));
        }
    }

    public List<PresetMod> Mods { get; set; } = [];

    /// <summary>"12 mods · MM preset" for the preset list.</summary>
    [JsonIgnore] public string Subtitle => $"{Mods.Count} mod{(Mods.Count == 1 ? "" : "s")}" + (Shared ? "  ·  shared by MM" : "");

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Tells the list to redraw the mod count after the list changed.</summary>
    public void Touch() => PropertyChanged?.Invoke(this, new(nameof(Subtitle)));

    /// <summary>True for presets shared by an MM server agent (read-only in the launcher).</summary>
    [JsonIgnore] public bool Shared { get; set; }

    /// <summary>Mods the preset listed that aren't on the Workshop (local mods); they can't be loaded.</summary>
    [JsonIgnore] public int SkippedLocal { get; set; }
}

/// <summary>
/// The DayZ Editor and what it needs. The Editor only works offline, and needs
/// Community Framework and Dabs Framework loaded before it.
/// </summary>
public static class DayZEditor
{
    public const ulong CommunityFramework = 1559212036;
    public const ulong DabsFramework = 2545327648;
    public const ulong Editor = 2250764298;

    public static readonly IReadOnlyList<PresetMod> Required =
    [
        new() { Id = CommunityFramework, Name = "CF" },
        new() { Id = DabsFramework, Name = "Dabs Framework" },
        new() { Id = Editor, Name = "DayZ-Editor" },
    ];

    /// <summary>Takes CF, Dabs Framework and DayZ-Editor out of a preset's own list (they're always loaded first anyway).</summary>
    public static EditorPreset Normalize(EditorPreset preset)
    {
        var ids = Required.Select(m => m.Id).ToHashSet();
        preset.Mods.RemoveAll(m => m.Id == 0 || ids.Contains(m.Id));
        return preset;
    }

    /// <summary>The full load order: the Editor's required mods first, then the preset's, without duplicates.</summary>
    public static List<PresetMod> LoadOrder(EditorPreset preset)
    {
        var list = new List<PresetMod>(Required);
        var seen = Required.Select(m => m.Id).ToHashSet();
        foreach (var m in preset.Mods)
            if (m.Id != 0 && seen.Add(m.Id)) list.Add(m);
        return list;
    }
}

/// <summary>
/// Reads and writes presets in the HTML format the official DayZ launcher (and Arma's)
/// exports ("Export preset to file"), and also accepts plain lists of Workshop IDs or links.
/// </summary>
public static partial class PresetFormat
{
    public const int MaxBytes = 1024 * 1024;
    public const int MaxMods = 500;

    [GeneratedRegex(@"<tr[^>]*data-type\s*=\s*""ModContainer""[^>]*>(?<row>.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 2000)]
    private static partial Regex RowRx();

    [GeneratedRegex(@"<td[^>]*data-type\s*=\s*""DisplayName""[^>]*>(?<name>.*?)</td>", RegexOptions.Singleline | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 2000)]
    private static partial Regex NameRx();

    [GeneratedRegex(@"(?:steamcommunity\.com/(?:sharedfiles|workshop)/filedetails/\?(?:[^""'\s<]*&)?id=)(?<id>\d{6,20})", RegexOptions.IgnoreCase)]
    private static partial Regex LinkRx();

    [GeneratedRegex(@"<strong>(?<name>[^<]{1,120})</strong>", RegexOptions.IgnoreCase)]
    private static partial Regex TitleRx();

    [GeneratedRegex(@"^\s*@?(?<id>\d{6,20})\s*$")]
    private static partial Regex IdLineRx();

    /// <summary>"1559212036  CF" or "1559212036 - CF": an ID, then a name that doesn't start with a digit.</summary>
    [GeneratedRegex(@"^\s*@?(?<id>\d{6,20})[\s\-\u2013\u2014|:]+(?<name>[^\d\s,;].*)$")]
    private static partial Regex IdNameLineRx();

    [GeneratedRegex(@"\(\s*\d+\s+mods?,\s*copied from MM Launcher\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex CopiedNoteRx();

    /// <summary>
    /// Parses an exported preset (HTML), or text with Workshop links or IDs (one per line,
    /// or separated by ; or ,). Never throws; returns an empty preset if nothing is found.
    /// </summary>
    public static EditorPreset Parse(string text, string fallbackName) => DayZEditor.Normalize(ParseList(text, fallbackName));

    /// <summary>
    /// Like <see cref="Parse"/>, but keeps every mod (including CF, Dabs Framework and the
    /// DayZ Editor), for general mod lists rather than Editor presets.
    /// </summary>
    public static EditorPreset ParseList(string text, string fallbackName)
    {
        // A deliberately awkward file could make the HTML patterns slow; give up on it instead.
        try { return ParseUnchecked(text, fallbackName); }
        catch (RegexMatchTimeoutException) { return new EditorPreset { Name = Clean(fallbackName, 80) }; }
    }

    private static EditorPreset ParseUnchecked(string text, string fallbackName)
    {
        if (text.Length > MaxBytes) text = text[..MaxBytes];
        var preset = new EditorPreset { Name = Clean(fallbackName, 80) };
        var seen = new HashSet<ulong>();
        bool namedFromText = false;

        void Add(ulong id, string name)
        {
            if (id == 0 || preset.Mods.Count >= MaxMods || !seen.Add(id)) return;
            preset.Mods.Add(new PresetMod { Id = id, Name = Clean(name, 120) is { Length: > 0 } n ? n : id.ToString() });
        }

        var rows = RowRx().Matches(text);
        if (rows.Count > 0)
        {
            if (TitleRx().Match(text) is { Success: true } title && Clean(title.Groups["name"].Value, 80) is { Length: > 0 } t)
                preset.Name = t;
            foreach (Match row in rows)
            {
                var body = row.Groups["row"].Value;
                var name = NameRx().Match(body) is { Success: true } n ? n.Groups["name"].Value : "";
                if (LinkRx().Match(body) is { Success: true } link && ulong.TryParse(link.Groups["id"].Value, out var id))
                    Add(id, name);
                else
                    preset.SkippedLocal++; // a local mod (no Workshop link)
            }
            return preset;
        }

        // Not a launcher export: a text list, one mod per line, as "Copy list" writes it
        // ("<Workshop link>  Name", or "<ID>  Name"), or just links / IDs. The first line without a
        // mod in it, if it comes before the mods, is the list's name.
        bool anyLinks = LinkRx().IsMatch(text);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.Length == 0) continue;
            if (anyLinks)
            {
                var links = LinkRx().Matches(line);
                if (links.Count == 0) { NameFrom(line); continue; }
                foreach (Match l in links)
                    if (ulong.TryParse(l.Groups["id"].Value, out var id))
                        Add(id, links.Count == 1 ? NameAfter(line, l.Index + l.Length) : "");
                continue;
            }
            if (IdNameLineRx().Match(line) is { Success: true } named && ulong.TryParse(named.Groups["id"].Value, out var namedId))
            {
                Add(namedId, named.Groups["name"].Value);
                continue;
            }
            bool found = false;
            foreach (var part in line.Split([';', ','], StringSplitOptions.RemoveEmptyEntries))
                if (IdLineRx().Match(part) is { Success: true } m && ulong.TryParse(m.Groups["id"].Value, out var id)) { Add(id, ""); found = true; }
            if (!found) NameFrom(line);
        }
        return preset;

        // A heading line before any mod names the list (minus the "(58 mods, copied from MM Launcher)" note).
        void NameFrom(string line)
        {
            if (preset.Mods.Count > 0 || namedFromText) return;
            var name = Clean(CopiedNoteRx().Replace(line, ""), 80).Trim().TrimStart('#').Trim();
            if (name.Length > 0) { preset.Name = name; namedFromText = true; }
        }
    }

    /// <summary>The text after a Workshop link on the same line: the mod's name, if one was written there.</summary>
    private static string NameAfter(string line, int end)
    {
        var rest = line[end..];
        rest = Regex.Replace(rest, @"^\S*", "");            // the rest of the link (&searchtext=…, a closing >)
        return rest.Trim().TrimStart('-', '\u2013', '\u2014', '|', ':', '\t').Trim();
    }

    /// <summary>
    /// A server's (or any) mod list as plain text, one mod per line, for the clipboard or a Discord
    /// message: "Name (N mods, copied from MM Launcher)", then "&lt;Workshop link&gt;  &lt;mod name&gt;".
    /// Reads back with <see cref="ParseList"/>, names included.
    /// </summary>
    public static string ToText(string name, IEnumerable<PresetMod> mods)
    {
        var list = mods.Where(m => m.Id != 0).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"{Clean(name, 80)} ({list.Count} mods, copied from MM Launcher)");
        foreach (var m in list)
            sb.AppendLine($"https://steamcommunity.com/sharedfiles/filedetails/?id={m.Id}  {Clean(m.Name, 120)}");
        return sb.ToString();
    }

    /// <summary>Writes a preset in the DayZ launcher's HTML format (it can import it back).</summary>
    public static string ToHtml(EditorPreset preset)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine("<html>");
        sb.AppendLine("  <!--Created by MM Launcher. Import it in MM Launcher (MODS > Import list, or the DAYZ EDITOR tab), or in the DayZ launcher (Mods > Presets > Import).-->");
        sb.AppendLine("  <head>");
        sb.AppendLine("    <meta name=\"arma:Type\" content=\"list\" />");
        sb.AppendLine($"    <meta name=\"arma:PresetName\" content=\"{WebUtility.HtmlEncode(preset.Name)}\" />");
        sb.AppendLine("    <meta name=\"generator\" content=\"MM Launcher\" />");
        sb.AppendLine($"    <title>DayZ</title>");
        sb.AppendLine("  </head>");
        sb.AppendLine("  <body>");
        sb.AppendLine($"    <h1>DayZ Mods - <strong>{WebUtility.HtmlEncode(preset.Name)}</strong></h1>");
        sb.AppendLine("    <div class=\"mod-list\">");
        sb.AppendLine("      <table>");
        foreach (var m in preset.Mods)
        {
            var url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={m.Id}";
            sb.AppendLine("        <tr data-type=\"ModContainer\">");
            sb.AppendLine($"          <td data-type=\"DisplayName\">{WebUtility.HtmlEncode(m.Name)}</td>");
            sb.AppendLine("          <td><span class=\"from-steam\">Steam</span></td>");
            sb.AppendLine($"          <td><a href=\"{url}\" data-type=\"Link\">{url}</a></td>");
            sb.AppendLine("        </tr>");
        }
        sb.AppendLine("      </table>");
        sb.AppendLine("    </div>");
        sb.AppendLine("  </body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    /// <summary>Decodes HTML entities, drops tags and control characters, trims and clips.</summary>
    public static string Clean(string s, int max)
    {
        s = WebUtility.HtmlDecode(Regex.Replace(s, "<[^>]*>", ""));
        s = new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return s.Length <= max ? s : s[..max];
    }
}

/// <summary>The player's own presets, stored as editor-presets.jsonc next to the settings.</summary>
public sealed class EditorPresetStore
{
    public List<EditorPreset> Presets { get; set; } = [];

    public static string FilePath => Path.Combine(LauncherSettings.DataFolder, "editor-presets.jsonc");

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    public static EditorPresetStore Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<EditorPresetStore>(File.ReadAllText(FilePath), ReadOptions) is { } store)
            {
                store.Presets = store.Presets.Where(p => p.Name.Length > 0).Select(DayZEditor.Normalize).ToList();
                return store;
            }
        }
        catch (JsonException) { }
        return new EditorPresetStore();
    }

    public void Save()
    {
        var sb = new StringBuilder();
        sb.AppendLine("// MM Launcher: your DayZ Editor presets (the DayZ Editor tab).");
        sb.AppendLine("// Each preset: Name, and Mods in load order (Id = Steam Workshop ID, Name as shown).");
        sb.AppendLine("// CF, Dabs Framework and DayZ-Editor are always loaded first and needn't be listed.");
        sb.AppendLine("// Managed by the launcher; safe to edit while it's closed.");
        sb.Append(JsonSerializer.Serialize(this, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        sb.AppendLine();
        File.WriteAllText(FilePath, sb.ToString());
    }
}
