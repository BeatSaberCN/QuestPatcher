using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using QuestPatcher.Core.Utils;
using QuestPatcher.Utils;
using Serilog;
using Version = SemanticVersioning.Version;

namespace QuestPatcher;

/// <summary>
/// Loads the changes between two QuestPatcher versions from the changelog in the repository.
/// </summary>
public static class ChangelogLoader
{
    private const string ChangelogUrl = "https://api.github.com/repos/BeatSaberCN/QuestPatcher/contents/{0}?ref=main";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Loads the changelog sections of the versions after <paramref name="current"/>
    /// up to and including <paramref name="latest"/>, in the UI language.
    /// </summary>
    /// <returns>The sections as markdown, or null if loading failed or no section matched.</returns>
    public static async Task<string?> TryLoadChanges(Version current, Version latest)
    {
        var fileName = Util.IsUiSimplifiedChinese ? "CHANGELOG.md" : "CHANGELOG.en.md";
        try
        {
            using var client = WebUtils.HttpClient;
            client.Timeout = Timeout;
            client.DefaultRequestHeaders.Accept.Clear();
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github.raw+json");

            var changelog = await client.GetStringAsync(string.Format(ChangelogUrl, fileName));
            var changes = ExtractChanges(changelog, current, latest);
            return changes.Length > 0 ? changes : null;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load the changes from {FileName}: {Message}", fileName, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Extracts the sections whose <c>## version</c> heading lies in
    /// (<paramref name="current"/>, <paramref name="latest"/>].
    /// The changelog must list the versions from newest to oldest.
    /// Sections without a valid version, e.g. unreleased changes, are skipped.
    /// </summary>
    private static string ExtractChanges(string changelog, Version current, Version latest)
    {
        var changes = new StringBuilder();
        var inRange = false;
        using var reader = new StringReader(changelog);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("## "))
            {
                var headingParts = line[3..].Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries);
                if (headingParts.Length == 0 || !Version.TryParse(headingParts[0], out var version))
                {
                    inRange = false;
                }
                else if (version <= current)
                {
                    // Every following section is older
                    break;
                }
                else
                {
                    inRange = version <= latest;
                }
            }

            if (inRange)
            {
                // Headings are shown two levels lower, because h2 and h3 are too large for the dialog
                changes.AppendLine(line.StartsWith('#') ? "##" + line : line);
            }
        }

        return changes.ToString().Trim();
    }
}
