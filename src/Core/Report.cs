using System.Text;
using System.Text.RegularExpressions;

namespace Afterglow.Core;

/// <summary>
/// Problem reports. Afterglow never sends one: it opens GitHub's "new issue" page with the text filled in, and the
/// user reads it and submits it there.
/// </summary>
public static partial class Report
{
    const string Issues = "https://github.com/ExfilBravo/afterglow/issues/new";
    const int Longest = 5000; // GitHub refuses much longer links, and signing in first makes them longer still

    static readonly Lock _lock = new();
    static readonly List<(string What, int Times, DateTime Last)> _problems = [];

    /// <summary>Remembers something that went wrong with a device, in memory only.</summary>
    public static void Note(string source, Exception e)
    {
        string what = Clean($"{source}: {e.GetType().Name}: {e.Message}");
        lock (_lock)
        {
            int at = _problems.FindIndex(p => p.What == what), times = at < 0 ? 1 : _problems[at].Times + 1;
            if (at >= 0) _problems.RemoveAt(at);
            _problems.Add((what, times, DateTime.Now));
            if (_problems.Count > 8) _problems.RemoveAt(0);
        }
    }

    public static List<string> Problems { get { lock (_lock) return [.. _problems.Select(p => p.Times == 1 ? p.What : $"{p.What} ({p.Times} times)")]; } }

    /// <summary>Takes out what could identify someone: their folder, their name, and device paths, which hold serial numbers.</summary>
    public static string Clean(string s)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), user = Environment.UserName, pc = Environment.MachineName;
        s = DevicePath().Replace(s, "(device)");
        if (home.Length > 3) s = s.Replace(home, "(home)", StringComparison.OrdinalIgnoreCase);
        s = HomePath().Replace(s, "(home)");
        foreach (string name in new[] { user, pc }) if (name.Length > 2) s = Regex.Replace(s, $@"\b{Regex.Escape(name)}\b", "(name)", RegexOptions.IgnoreCase);
        return s;
    }

    [GeneratedRegex(@"\\\\[?.]\\[^\s'""]+")] private static partial Regex DevicePath();
    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\\r\n:*?""<>|]+")] private static partial Regex HomePath();

    public static string Lights(IEnumerable<Zone> zones, Func<Zone, ZoneSetting> setting)
    {
        var b = new StringBuilder();
        foreach (var z in zones)
        {
            var s = setting(z);
            string name = z.DeviceName is { } d && d != z.Name ? $"{d}, {z.Name}" : z.Name;
            b.Append($"- {name}: {(z.Fixed ? z.MaxLeds : s.Leds)} LEDs, {(s.On ? "on" : "off")}");
            if (s.Parts is { } p) b.Append(p.Count == 0 ? ", nothing plugged in" : ", matched to " + string.Join(" and ", p));
            b.Append(z.OptIn ? ", through OpenRGB\n" : "\n");
        }
        return b.Length == 0 ? "- None found\n" : b.ToString();
    }

    public static string Text(string words, string details) => $"### What went wrong\n\n{words.Trim()}\n\n### Details from Afterglow\n\n{details.Trim()}\n";

    /// <summary>The link that opens the filled-in page. Cut is true when it had to be shortened.</summary>
    public static (string Url, bool Cut) Link(string words, string details)
    {
        words = words.Trim();
        string first = words.Split('\n')[0].Trim();
        string title = first.Length <= 70 ? first : Shorten(first, 70) + "…";
        string Url(string w, string d) => $"{Issues}?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(Text(w, d))}";
        string url = Url(words, details);
        if (url.Length <= Longest) return (url, false);
        const string more = "\n\n(Shortened. The full report was copied, so paste it here.)";
        // The person's own words matter most, so the details give way first.
        for (int keep = details.Length; keep > 0; keep -= 100) if ((url = Url(words, Shorten(details, keep) + more)).Length <= Longest) return (url, true);
        for (int keep = words.Length; keep > 0; keep -= 20) if ((url = Url(Shorten(words, keep) + more, "")).Length <= Longest) return (url, true);
        return (Issues, true);
    }

    /// <summary>Never cuts a character that takes two places, like an emoji, in half.</summary>
    static string Shorten(string s, int to) => to >= s.Length ? s : s[..(to > 0 && char.IsHighSurrogate(s[to - 1]) ? to - 1 : to)];
}
