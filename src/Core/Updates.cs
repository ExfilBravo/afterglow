using System.Text.Json;
using System.Text.RegularExpressions;

namespace Afterglow.Core;

/// <summary>Asks GitHub which version is newest. It sends nothing about the PC, and downloads nothing else.</summary>
public static partial class Updates
{
    const string Repo = "ExfilBravo/afterglow";

    /// <summary>Like 1.2.0 or 1.2.0-beta.1. Anything else is ignored, so an odd answer can't end up in a link.</summary>
    [GeneratedRegex(@"^v?(\d{1,5})\.(\d{1,5})\.(\d{1,5})(?:-beta\.(\d{1,5}))?$")] private static partial Regex Shape();

    static (int, int, int, int)? Read(string? v) => v != null && Shape().Match(v) is { Success: true } m
        ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : int.MaxValue)
        : null; // the finished version comes after its betas

    public static bool Newer(string? found, string mine) => Read(found) is { } f && Read(mine) is { } m && f.CompareTo(m) > 0;

    /// <summary>"1.2.0 beta 2" for "1.2.0-beta.2".</summary>
    public static string Say(string version) => version.TrimStart('v').Replace("-beta.", " beta ");

    public static string Page(string version) => $"https://github.com/{Repo}/releases/tag/v{version.TrimStart('v')}";

    /// <summary>The version in GitHub's answer, or null if there isn't a sensible one.</summary>
    public static string? Parse(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String && Read(t.GetString()) != null ? t.GetString()!.TrimStart('v') : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The newest version, or null when GitHub can't be reached.</summary>
    public static async Task<string?> Newest()
    {
        try
        {
            using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1 << 20 };
            web.DefaultRequestHeaders.UserAgent.ParseAdd("Afterglow"); // GitHub refuses requests without one
            return Parse(await web.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest").ConfigureAwait(false));
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return null; }
    }
}
